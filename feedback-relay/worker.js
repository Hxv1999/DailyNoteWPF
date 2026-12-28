/**
 * 每日速记 · 意见反馈中转（Cloudflare Worker）
 *
 * 作用：接收应用内「意见反馈」窗口提交的内容，用服务端保存的 GitHub Token
 *      以仓库维护者身份创建 Issue，因此提交反馈的用户不需要 GitHub 账号、也不需要登录。
 *
 * 部署（免费，约 2 分钟，详见 README.md）：
 *   1. 打开 dash.cloudflare.com → Workers & Pages → Create → Create Worker
 *   2. 把本文件全部代码粘贴进去并 Deploy
 *   3. Worker → Settings → Variables and Secrets → 添加加密 Secret：
 *        GITHUB_TOKEN = 细粒度 PAT（仅 DailyNoteWPF 仓库，Issues: Read and write）
 *   4. 复制 Worker 地址（如 https://dailynote-feedback.xxx.workers.dev）
 *      填入 Windows ui.json / feedback.json 的 feedbackEndpoint，或飞牛 data/feedback.json 的 endpoint
 *
 * 环境变量：
 *   GITHUB_TOKEN    必填，GitHub 细粒度个人访问令牌（仅 Issues 读写 + Metadata 只读）
 *   GITHUB_REPO     选填，默认 Hxv1999/DailyNoteWPF
 *   ALLOWED_ORIGINS 选填，逗号分隔的来源白名单；留空或 * 表示允许任意来源（桌面端无 Origin）
 */

const DEFAULT_REPO = 'Hxv1999/DailyNoteWPF';
const TYPES = {
  bug: '问题反馈',
  feature: '功能建议',
  other: '其他',
};
const MAX_TITLE = 120;
const MAX_DESC = 3000;
const MAX_CONTACT = 120;

// 轻量内存限流：同一个 Worker 实例内每 IP 每小时最多 8 条（实例回收后自动清零，仅作基础防刷）
const rateBuckets = new Map();
function rateLimited(ip) {
  const now = Date.now();
  const hour = 3600 * 1000;
  const list = (rateBuckets.get(ip) || []).filter((t) => now - t < hour);
  if (list.length >= 8) return true;
  list.push(now);
  rateBuckets.set(ip, list);
  if (rateBuckets.size > 2000) {
    for (const [k, v] of rateBuckets) {
      if (!v.length || now - v[v.length - 1] >= hour) rateBuckets.delete(k);
    }
  }
  return false;
}

function corsHeaders(env, request) {
  const allow = (env.ALLOWED_ORIGINS || '*').trim();
  let origin = '*';
  if (allow !== '*') {
    const list = allow.split(',').map((s) => s.trim()).filter(Boolean);
    const reqOrigin = request.headers.get('Origin') || '';
    // 桌面端（WPF / 飞牛服务端）没有 Origin，直接放行
    origin = !reqOrigin || list.includes(reqOrigin) ? (reqOrigin || '*') : '';
  }
  const headers = {
    'Access-Control-Allow-Methods': 'POST, GET, OPTIONS',
    'Access-Control-Allow-Headers': 'Content-Type',
    'Access-Control-Max-Age': '86400',
    'Content-Type': 'application/json; charset=utf-8',
  };
  if (origin) headers['Access-Control-Allow-Origin'] = origin;
  return headers;
}

function json(env, request, status, obj) {
  return new Response(JSON.stringify(obj), { status, headers: corsHeaders(env, request) });
}

function cleanText(v, max) {
  if (typeof v !== 'string') return '';
  return v.replace(/\r\n/g, '\n').replace(/\u0000/g, '').trim().slice(0, max);
}

function buildIssueBody(data) {
  const typeName = TYPES[data.type] || TYPES.other;
  const lines = [];
  lines.push('### 反馈类型');
  lines.push(typeName);
  lines.push('');
  lines.push('### 详细描述');
  lines.push(data.description);
  lines.push('');
  if (data.contact) {
    lines.push('### 联系方式');
    lines.push(data.contact);
    lines.push('');
  }
  if (data.meta) {
    lines.push('### 环境信息');
    lines.push('```');
    lines.push(data.meta);
    lines.push('```');
    lines.push('');
  }
  lines.push('---');
  lines.push('*通过「每日速记」应用内反馈窗口免登录提交*');
  return lines.join('\n');
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === 'OPTIONS') {
      return new Response(null, { status: 204, headers: corsHeaders(env, request) });
    }
    if (request.method === 'GET' && (url.pathname === '/' || url.pathname === '/health')) {
      return json(env, request, 200, {
        ok: true,
        service: 'dailynote-feedback-relay',
        repo: env.GITHUB_REPO || DEFAULT_REPO,
      });
    }
    if (request.method !== 'POST') {
      return json(env, request, 405, { ok: false, error: 'method_not_allowed' });
    }
    if (!env.GITHUB_TOKEN) {
      return json(env, request, 500, { ok: false, error: 'server_not_configured', message: '反馈通道尚未配置 GitHub 令牌' });
    }

    const ip = request.headers.get('CF-Connecting-IP') || 'unknown';
    if (rateLimited(ip)) {
      return json(env, request, 429, { ok: false, error: 'rate_limited', message: '提交太频繁，请稍后再试' });
    }

    let body;
    try {
      body = await request.json();
    } catch {
      return json(env, request, 400, { ok: false, error: 'invalid_json', message: '请求格式不正确' });
    }
    if (!body || typeof body !== 'object') {
      return json(env, request, 400, { ok: false, error: 'invalid_body', message: '请求内容为空' });
    }
    // 蜜罐字段：正常表单不会填写
    if (typeof body.website === 'string' && body.website.trim() !== '') {
      return json(env, request, 200, { ok: true, issue_url: '', issue_number: 0 });
    }

    const type = (TYPES[body.type] ? body.type : 'other');
    const description = cleanText(body.description, MAX_DESC);
    if (description.length < 2) {
      return json(env, request, 400, { ok: false, error: 'description_required', message: '请填写详细描述' });
    }
    let title = cleanText(body.title, 80);
    if (!title) {
      const firstLine = description.split('\n')[0].trim();
      title = firstLine.length > 24 ? firstLine.slice(0, 24) + '…' : firstLine;
    }
    const contact = cleanText(body.contact, MAX_CONTACT);
    const meta = cleanText(body.meta, 600);
    const fullTitle = ('[' + TYPES[type] + '] ' + title).slice(0, MAX_TITLE);

    const repo = (env.GITHUB_REPO || DEFAULT_REPO).trim();
    let ghRes;
    try {
      ghRes = await fetch('https://api.github.com/repos/' + repo + '/issues', {
        method: 'POST',
        headers: {
          Authorization: 'Bearer ' + env.GITHUB_TOKEN,
          Accept: 'application/vnd.github+json',
          'Content-Type': 'application/json',
          'User-Agent': 'DailyNote-Feedback-Relay/1.0',
          'X-GitHub-Api-Version': '2022-11-28',
        },
        body: JSON.stringify({
          title: fullTitle,
          body: buildIssueBody({ type, description, contact, meta }),
        }),
      });
    } catch (e) {
      return json(env, request, 502, { ok: false, error: 'github_unreachable', message: '连接 GitHub 失败，请稍后再试' });
    }

    let ghData = null;
    try { ghData = await ghRes.json(); } catch { ghData = null; }
    if (!ghRes.ok) {
      const msg = (ghData && ghData.message) ? String(ghData.message).slice(0, 200) : ('GitHub HTTP ' + ghRes.status);
      return json(env, request, 502, { ok: false, error: 'github_error', message: 'GitHub 返回错误：' + msg });
    }
    return json(env, request, 200, {
      ok: true,
      issue_url: (ghData && ghData.html_url) || '',
      issue_number: (ghData && ghData.number) || 0,
    });
  },
};