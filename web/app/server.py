#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
每日速记 Web 版后端 —— 零第三方依赖，Python 标准库实现。
数据持久化到本地 /data 卷（飞牛 NAS 挂载目录），按日期存统一加密格式 .hx 文件；
.hx = 魔数头 + XOR 混淆的 Base64 JSON，Windows 桌面端与飞牛端共用同一密钥和文件。
图片以 base64 内嵌在笔记里，避免额外文件管理。

鉴权：
  - 飞牛统一网关模式（设置 NOTE_SOCKET）：只监听 Unix Socket，校验网关转发的
    X-Trim-Userid / X-Trim-Username，不暴露 TCP 端口；
  - 独立端口模式（Docker / 本地）：所有笔记与配置接口需访问密钥登录后的 HttpOnly Cookie，
    首次启动自动生成密钥到数据目录 access_token.txt（可用 NOTE_ACCESS_TOKEN 覆盖）。

API:
  GET  /api/dates          列出所有有内容的日期
  GET  /api/note?date=...  读取某天笔记 {html, text, updated}
  POST /api/note           保存 {date, html, text}
  POST /api/settings       保存设置 JSON
  GET  /api/settings       读取设置
  GET  /api/health         健康检查（仅返回 ok 与版本号，不含用户数据）
  GET  /api/data-dir       查询当前笔记数据目录与可选目录
  POST /api/data-dir       切换笔记数据目录 {path}
  GET  /api/sync/notes     批量导出全部笔记（供桌面端下载）
  POST /api/sync/notes     批量导入笔记（供桌面端上传，按 updated 合并）
  POST /api/login          访问密钥登录（独立端口模式）
  POST /api/logout         退出登录
"""
import os
import json
import re
import html
import base64
import hmac
import secrets
import socket
import threading
import time
from datetime import datetime
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
from urllib.parse import urlparse, parse_qs

# ROOT_DIR 是配置根目录（settings.json 固定放这里，切换数据目录不会丢设置）
ROOT_DIR = os.environ.get("NOTE_DATA_DIR", "/data")
os.makedirs(ROOT_DIR, exist_ok=True)
STATIC_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "static")

SETTINGS_FILE = os.path.join(ROOT_DIR, "settings.json")

MIME = {
    ".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8",
    ".js": "application/javascript; charset=utf-8", ".ico": "image/x-icon",
    ".png": "image/png", ".svg": "image/svg+xml", ".json": "application/json; charset=utf-8",
}
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
# 笔记键：基础日期 yyyy-MM-dd，或同一天的第 N 篇 yyyy-MM-dd-N
NOTE_KEY_RE = re.compile(r"^(\d{4}-\d{2}-\d{2})(?:-(\d+))?$")
NOTE_FILE_RE = re.compile(r"^(\d{4}-\d{2}-\d{2}(?:-\d+)?)\.(hx|json|txt)$")
_lock = threading.Lock()

# ===== 鉴权：网关模式复用 fnOS 登录态；独立端口模式使用访问密钥 + HttpOnly Cookie =====
GATEWAY_SOCKET = os.environ.get("NOTE_SOCKET", "").strip()
GATEWAY_MODE = bool(GATEWAY_SOCKET)
GATEWAY_PREFIX = os.environ.get("NOTE_GATEWAY_PREFIX", "/app/dailynote").rstrip("/")
GATEWAY_USER_RE = re.compile(r"^[\w.\-@]{1,64}$")
SESSION_COOKIE = "dn_session"
SESSION_TTL = 30 * 24 * 3600
SESSIONS = {}
ACCESS_TOKEN = ""
if not GATEWAY_MODE:
    ACCESS_TOKEN = os.environ.get("NOTE_ACCESS_TOKEN", "").strip()
    if not ACCESS_TOKEN:
        token_file = os.path.join(ROOT_DIR, "access_token.txt")
        try:
            if os.path.isfile(token_file):
                ACCESS_TOKEN = open(token_file, encoding="utf-8").read().strip()
            if not ACCESS_TOKEN:
                ACCESS_TOKEN = secrets.token_hex(24)
                with open(token_file, "w", encoding="utf-8") as f:
                    f.write(ACCESS_TOKEN + "\n")
                os.chmod(token_file, 0o600)
            print("每日速记访问密钥已保存至: %s" % token_file, flush=True)
        except OSError as ex:
            print("警告：无法写入访问密钥文件：%s；请设置 NOTE_ACCESS_TOKEN 环境变量" % ex, flush=True)

DEFAULT_SETTINGS = {
    "theme": "light",           # light / dark / system
    "icon_style": "auto",       # auto（跟随主题） / light / dark
    "paper_color": "经典",
    "default_font": "",         # 编辑器默认字体；空表示浏览器/系统默认
    "data_dir": "",             # 笔记存放目录；为空表示用 ROOT_DIR（容器挂载的 /data）
    "rules": [
        {"name": "数字点", "template": "{n}.", "start": 1, "enabled": True},
        {"name": "数字顿号", "template": "{n}、", "start": 1, "enabled": True},
        {"name": "括号数字", "template": "({n})", "start": 1, "enabled": True},
        {"name": "大写字母", "template": "{A}.", "start": 1, "enabled": True},
        {"name": "圈号", "template": "{O}", "start": 1, "enabled": True},
        {"name": "中文数字", "template": "{C}、", "start": 1, "enabled": True},
        {"name": "多级数字", "template": "{n}.{n}", "start": 1, "enabled": True},
    ],
}


LOGIN_HTML = """<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="UTF-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>每日速记 · 访问验证</title>
<style>
*{box-sizing:border-box}body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;
font-family:"Microsoft YaHei UI",system-ui,sans-serif;background:#f4f7fb;color:#1f2d3d}
.card{width:min(92vw,360px);background:#fff;border-radius:18px;padding:28px 26px;box-shadow:0 12px 36px rgba(31,45,61,.10)}
h1{margin:0 0 6px;font-size:19px}p{margin:0 0 18px;font-size:13px;color:#64748b;line-height:1.6}
input{width:100%;padding:11px 13px;border:1px solid #d8e1ec;border-radius:10px;font-size:14px;outline:none}
input:focus{border-color:#5b8cd1}button{width:100%;margin-top:14px;padding:11px;border:0;border-radius:10px;
background:#4b7ec4;color:#fff;font-size:14px;font-weight:600;cursor:pointer}
#err{margin-top:10px;font-size:12px;color:#d64545;min-height:16px}
</style></head><body><div class="card">
<h1>每日速记 · 访问验证</h1>
<p>该服务已启用访问鉴权。请输入访问密钥（位于数据目录的 <code>access_token.txt</code>，或由部署时设置的 <code>NOTE_ACCESS_TOKEN</code> 指定）。</p>
<input id="tok" type="password" placeholder="访问密钥" autocomplete="current-password">
<button id="btn" type="button">进入</button><div id="err"></div>
</div><script>
function login(){
  var t=document.getElementById('tok').value.trim(),e=document.getElementById('err');
  if(!t){e.textContent='请输入访问密钥';return}
  e.textContent='';
  fetch('api/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({token:t})})
    .then(function(r){return r.json().then(function(d){return {ok:r.ok,d:d}})})
    .then(function(x){if(x.ok&&x.d.ok){location.reload()}else{e.textContent='访问密钥不正确'}})
    .catch(function(){e.textContent='请求失败，请稍后重试'});
}
document.getElementById('btn').onclick=login;
document.getElementById('tok').onkeydown=function(ev){if(ev.key==='Enter')login()};
</script></body></html>"""


def data_dir():
    """当前笔记数据目录：settings.data_dir 优先，否则用挂载根目录。"""
    s = read_json(SETTINGS_FILE, {}) or {}
    p = s.get("data_dir") if isinstance(s, dict) else ""
    if isinstance(p, str) and p.strip():
        p = os.path.abspath(p)
        try:
            os.makedirs(p, exist_ok=True)
            return p
        except Exception:
            pass
    return ROOT_DIR


def note_path(date):
    return os.path.join(data_dir(), date + ".json")


def txt_path(date):
    return os.path.join(data_dir(), date + ".txt")


# ===== 统一加密格式 .hx：魔数头 + XOR 混淆的 Base64 JSON，Windows / 飞牛共用同一密钥 =====
HX_MAGIC = "HXNOTE1"
HX_KEY = b"DailyNote.HX.2026.hxnote.v1"


def hx_path(date):
    return os.path.join(data_dir(), date + ".hx")


def hx_encode(obj):
    raw = json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    enc = bytes(b ^ HX_KEY[i % len(HX_KEY)] for i, b in enumerate(raw))
    return HX_MAGIC + "\n" + base64.b64encode(enc).decode("ascii") + "\n"


def hx_decode(path):
    try:
        with open(path, "r", encoding="utf-8") as f:
            lines = [ln.strip() for ln in f if ln.strip()]
        if len(lines) < 2 or lines[0] != HX_MAGIC:
            return None
        enc = base64.b64decode("".join(lines[1:]))
        raw = bytes(b ^ HX_KEY[i % len(HX_KEY)] for i, b in enumerate(enc))
        obj = json.loads(raw.decode("utf-8"))
        return obj if isinstance(obj, dict) else None
    except Exception:
        return None


def read_hx(date):
    return hx_decode(hx_path(date))


# ===== 便签（多个命名便签，与每日速记分开）：单独一个 stickies.hx，两端整体同步 =====
def stickies_path():
    return os.path.join(data_dir(), "stickies.hx")


def read_stickies():
    d = hx_decode(stickies_path())
    if not isinstance(d, dict):
        return {"stickies": [], "updated": ""}
    items = d.get("stickies", [])
    if not isinstance(items, list):
        items = []
    clean = []
    for it in items:
        if not isinstance(it, dict):
            continue
        clean.append({
            "id": str(it.get("id", "") or ""),
            "name": str(it.get("name", "") or "未命名便签"),
            "html": str(it.get("html", "") or ""),
            "text": str(it.get("text", "") or ""),
            "updated": str(it.get("updated", "") or ""),
        })
    return {"stickies": clean, "updated": str(d.get("updated", "") or "")}


def write_stickies(obj):
    items = obj.get("stickies", []) if isinstance(obj, dict) else []
    if not isinstance(items, list):
        items = []
    updated = (obj.get("updated", "") if isinstance(obj, dict) else "") or datetime.now().isoformat(timespec="seconds")
    data = {"stickies": items, "updated": str(updated)}
    tmp = stickies_path() + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(data))
    os.replace(tmp, stickies_path())
    return data["updated"]


def backup_legacy(date):
    """迁移：旧 .txt/.json/.rich 改名为 .hxbak 备份，之后只认 .hx。"""
    for ext in (".txt", ".json", ".rich.xamlpkg"):
        p = os.path.join(data_dir(), date + ext)
        if not os.path.isfile(p):
            continue
        try:
            bak = p + ".hxbak"
            if os.path.exists(bak):
                os.remove(bak)
            os.rename(p, bak)
        except Exception:
            pass


def write_note(date, obj):
    """写统一 .hx；图片统一在 html 字段（base64 data URI），并把旧格式文件改名备份。"""
    obj = dict(obj)
    # 图片/富文本一律以 html 为唯一载体。不再保留桌面端旧的 rich（WPF 私有 XamlPackage）：
    # 它只含 Windows 自己贴的图，飞牛保存后会让 Windows 端误用旧图而看不到新图。
    obj["rich"] = ""
    # text 由 html 重新生成，保证每个 <p> 之间只有一个 \n。
    # 图片 <img> 在 text 里用占位符表示，让 Windows 能识别图片段落的位置。
    if obj.get("html"):
        obj["text"] = html_to_text(obj["html"])
    tmp = hx_path(date) + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(obj))
    os.replace(tmp, hx_path(date))
    backup_legacy(date)


def html_to_text(html_str):
    """contenteditable 的 HTML -> 桌面版 txt 的纯文本（每行一段）。
    图片 <img> 用 \\uFFFC 占位（与 WPF 图片段落一致），让两端纯文本也能对齐。"""
    s = html_str or ""
    s = re.sub(r"(?i)<br\s*/?>", "\n", s)
    # 图片占位符：WPF 的 FlowDocument 把图片段落读成 \uFFFC
    s = re.sub(r"(?i)<img\b[^>]*/?>", "\ufffc", s)
    s = re.sub(r"(?i)</(?:p|div|li|h[1-6]|tr)>", "\n", s)
    s = re.sub(r"(?s)<[^>]+>", "", s)
    s = html.unescape(s)
    lines = [ln.rstrip() for ln in s.splitlines()]
    while lines and not lines[-1].strip():
        lines.pop()
    return "\n".join(lines)


def write_text(path, text):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(text)
    os.replace(tmp, path)


def read_note(date):
    """读取某天笔记：优先统一加密格式 .hx；未迁移的旧数据按文件修改时间取 .json/.txt。"""
    d = read_hx(date)
    if d is not None:
        return {
            "html": d.get("html", ""),
            "text": d.get("text", ""),
            "updated": d.get("updated", ""),
            "rich": d.get("rich", ""),
        }

    jp = note_path(date)
    tp = txt_path(date)
    j_mtime = os.path.getmtime(jp) if os.path.isfile(jp) else 0
    t_mtime = os.path.getmtime(tp) if os.path.isfile(tp) else 0

    if j_mtime and j_mtime >= t_mtime:
        data = read_json(jp, {"html": "", "text": ""})
        if not isinstance(data, dict):
            data = {}
        return {
            "html": data.get("html", ""),
            "text": data.get("text", ""),
            "updated": data.get("updated", ""),
        }

    if t_mtime:
        try:
            with open(tp, "r", encoding="utf-8") as f:
                text = f.read()
        except UnicodeDecodeError:
            try:
                with open(tp, "r", encoding="gbk") as f:
                    text = f.read()
            except Exception:
                text = ""
        except Exception:
            text = ""
        html_body = "".join("<p>" + html.escape(line) + "</p>" for line in text.splitlines())
        return {"html": html_body, "text": text, "updated": ""}

    return {"html": "", "text": ""}


def authorized_dirs():
    """fnOS 通过环境变量注入的、用户已授权的共享文件夹路径（冒号分隔）。"""
    out = []
    for key in ("NOTE_ACCESSIBLE_DIRS", "NOTE_DATA_SHARE_PATHS"):
        raw = os.environ.get(key, "") or ""
        # os.pathsep：飞牛 Linux 为冒号，本地 Windows 为分号（避免切开 C: 盘符）
        for p in raw.split(os.pathsep):
            p = p.strip()
            if p and os.path.isdir(p):
                out.append(p)
    return out


def available_dirs():
    """列出可供选择的笔记目录：用户授权目录本身 + 其下的子目录 + ROOT_DIR 子目录。"""
    dirs = []

    def add(p):
        if p and p not in dirs:
            dirs.append(p)

    # 已授权的共享文件夹本身（用户最常想选的就是它）
    for p in authorized_dirs():
        add(p)
    # 授权文件夹下的一级子目录（方便直接选到里面的笔记文件夹）
    for p in authorized_dirs():
        try:
            for name in sorted(os.listdir(p)):
                fp = os.path.join(p, name)
                if os.path.isdir(fp) and not name.startswith("."):
                    add(fp)
        except Exception:
            pass
    # 默认挂载目录的子目录
    try:
        for name in sorted(os.listdir(ROOT_DIR)):
            fp = os.path.join(ROOT_DIR, name)
            if os.path.isdir(fp) and not name.startswith("."):
                add(fp)
    except Exception:
        pass
    return dirs


def read_json(path, default):
    try:
        with open(path, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return default


def write_json(path, obj):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(obj, f, ensure_ascii=False)
    os.replace(tmp, path)


def load_settings():
    s = read_json(SETTINGS_FILE, None)
    if not isinstance(s, dict):
        s = dict(DEFAULT_SETTINGS)
    merged = dict(DEFAULT_SETTINGS)
    merged.update(s)
    return merged


def list_keys(include_empty_hx=True):
    """列出全部笔记键（yyyy-MM-dd 或 yyyy-MM-dd-N），同一天按序号倒序。

    新版 .hx 即使暂时为空也算一篇（用户主动新建）；旧 .json/.txt 仍要求有内容，
    避免把迁移残留的空文件显示出来。
    """
    keys = set()
    current = data_dir()
    try:
        names = os.listdir(current)
    except Exception:
        names = []
    for name in names:
        m = NOTE_FILE_RE.match(name)
        if not m:
            continue
        key = m.group(1)
        if m.group(2) == "hx":
            data = hx_decode(os.path.join(current, name)) or {}
            text = data.get("text", "")
            if include_empty_hx or (text and text.strip()):
                keys.add(key)
        elif m.group(2) == "json":
            data = read_json(os.path.join(current, name), {})
            if data.get("text", "").strip():
                keys.add(key)
        else:
            try:
                with open(os.path.join(current, name), "r", encoding="utf-8") as f:
                    if f.read().strip():
                        keys.add(key)
            except Exception:
                pass

    def sort_key(k):
        km = NOTE_KEY_RE.match(k)
        return (km.group(1), int(km.group(2) or 0))

    return sorted(keys, key=sort_key, reverse=True)


def list_dates():
    """日历/年月筛选用的唯一日期列表。"""
    days = set()
    for key in list_keys():
        km = NOTE_KEY_RE.match(key)
        if km:
            days.add(km.group(1))
    return sorted(days, reverse=True)


def next_note_key(date):
    """为指定日期分配下一个笔记键：yyyy-MM-dd-1、-2 …（基础文件记为 0）。"""
    if not DATE_RE.match(date):
        return ""
    max_idx = 0
    try:
        names = os.listdir(data_dir())
    except Exception:
        names = []
    for name in names:
        m = NOTE_FILE_RE.match(name)
        if not m:
            continue
        km = NOTE_KEY_RE.match(m.group(1))
        if not km or km.group(1) != date:
            continue
        idx = int(km.group(2) or 0)
        if idx > max_idx:
            max_idx = idx
    return date + "-" + str(max_idx + 1)


def note_exists(key):
    """某个笔记键是否已有文件（任一格式）。"""
    if not NOTE_KEY_RE.match(key or ""):
        return False
    return (os.path.isfile(hx_path(key)) or os.path.isfile(note_path(key))
            or os.path.isfile(txt_path(key)))


def delete_note(key):
    """删除一篇笔记（含所有格式镜像与 .hxbak 备份）。"""
    if not NOTE_KEY_RE.match(key or ""):
        return False
    paths = [note_path(key), txt_path(key), hx_path(key),
             os.path.join(data_dir(), key + ".rich.xamlpkg")]
    for p in paths:
        for f in (p, p + ".hxbak"):
            try:
                if os.path.isfile(f):
                    os.remove(f)
            except Exception:
                pass
    return True


def move_note(old_key, new_date):
    """把一篇笔记移动到新日期，返回新键。
    目标日期优先：目标日期没有任何笔记→用基础键（无编号，如 12-14）；
    目标日期已有笔记→顺延下一个可用序号（已有 12-14-1 则得到 12-14-2），绝不覆盖已有笔记。"""
    if not NOTE_KEY_RE.match(old_key or "") or not DATE_RE.match(new_date or ""):
        return old_key
    old_hx = hx_path(old_key)
    if not os.path.isfile(old_hx):
        return old_key
    # 目标日期是否已存在别的笔记（排除自己）
    target_has_other = False
    try:
        for name in os.listdir(data_dir()):
            m = NOTE_FILE_RE.match(name)
            if not m:
                continue
            key = m.group(1)
            if key == old_key:
                continue
            km = NOTE_KEY_RE.match(key)
            if km and km.group(1) == new_date:
                target_has_other = True
                break
    except Exception:
        pass
    if not target_has_other:
        target = new_date
    else:
        target = next_note_key(new_date)
    if target == old_key:
        return old_key
    try:
        with open(old_hx, "rb") as f:
            data = f.read()
        tmp = hx_path(target) + ".tmp"
        with open(tmp, "wb") as f:
            f.write(data)
        os.replace(tmp, hx_path(target))
        delete_note(old_key)
        return target
    except Exception:
        return old_key


def search_notes(query):
    """按内容搜索：返回匹配的笔记键（含同日序号）+ 命中片段，按日期倒序。"""
    query = (query or "").strip()
    if not query:
        return []
    needle = query.lower()
    current = data_dir()
    results = []
    try:
        names = os.listdir(current)
    except Exception:
        names = []
    for name in names:
        m = NOTE_FILE_RE.match(name)
        if not m:
            continue
        key = m.group(1)
        if m.group(2) == "hx":
            data = hx_decode(os.path.join(current, name)) or {}
            text = data.get("text", "")
        elif m.group(2) == "json":
            data = read_json(os.path.join(current, name), {})
            text = data.get("text", "")
        else:
            try:
                with open(os.path.join(current, name), "r", encoding="utf-8") as f:
                    text = f.read()
            except Exception:
                text = ""
        text = text or ""
        idx = text.lower().find(needle)
        if idx < 0:
            continue
        start = max(0, idx - 12)
        snippet = text[start:start + 60].replace("\n", " ").replace("\r", " ")
        results.append({"date": key, "snippet": snippet})

    def sort_key(x):
        km = NOTE_KEY_RE.match(x["date"])
        return (km.group(1), int(km.group(2) or 0)) if km else (x["date"], 0)

    results.sort(key=sort_key, reverse=True)
    return results


class Handler(BaseHTTPRequestHandler):
    server_version = "DailyNoteWeb/1.0"

    def log_message(self, fmt, *args):
        # 精简日志，只记录错误
        if args and str(args[1]).startswith(("4", "5")):
            super().log_message(fmt, *args)

    def _send(self, code, body, content_type="application/json; charset=utf-8", extra_headers=None):
        if isinstance(body, (dict, list)):
            body = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        for k, v in (extra_headers or {}).items():
            self.send_header(k, v)
        self.end_headers()
        self.wfile.write(body)

    def _body(self):
        try:
            length = int(self.headers.get("Content-Length", 0))
            return json.loads(self.rfile.read(length).decode("utf-8"))
        except Exception:
            return {}

    # ---------- 鉴权与路由 ----------
    def _route(self):
        parsed = urlparse(self.path)
        path = parsed.path
        # 统一网关转发可能保留 /app/dailynote 前缀，也可能已剥离，两种都兼容
        if GATEWAY_PREFIX and (path == GATEWAY_PREFIX or path.startswith(GATEWAY_PREFIX + "/")):
            path = path[len(GATEWAY_PREFIX):] or "/"
        return parsed, path

    def _cookie(self, name):
        for part in self.headers.get("Cookie", "").split(";"):
            k, sep, v = part.strip().partition("=")
            if sep and k == name:
                return v
        return ""

    def _gateway_user(self):
        uid = (self.headers.get("X-Trim-Userid") or "").strip()
        uname = (self.headers.get("X-Trim-Username") or "").strip()
        if GATEWAY_USER_RE.match(uid) and GATEWAY_USER_RE.match(uname):
            return uid
        return ""

    def _session_ok(self):
        sid = self._cookie(SESSION_COOKIE)
        if not sid:
            return False
        exp = SESSIONS.get(sid)
        if exp and exp > time.time():
            return True
        SESSIONS.pop(sid, None)
        return False

    def _authorized(self, path):
        if path == "/api/health":
            return True
        if GATEWAY_MODE:
            # 网关已校验 NAS 登录态；缺少身份头即视为绕过网关的裸访问
            return bool(self._gateway_user())
        if path == "/api/login":
            return True
        return self._session_ok()

    def _deny(self, path):
        if GATEWAY_MODE:
            return self._send(403, {"error": "forbidden: NAS login required"})
        if path.startswith("/api/"):
            return self._send(401, {"error": "unauthorized"})
        return self._send(401, LOGIN_HTML, "text/html; charset=utf-8")

    def do_GET(self):
        parsed, path = self._route()
        if not self._authorized(path):
            return self._deny(path)

        if path == "/api/health":
            return self._send(200, {"ok": True, "version": "1.0.9-5"})

        if path == "/api/data-dir":
            s = load_settings()
            return self._send(200, {
                "current": data_dir(),
                "root": ROOT_DIR,
                "path": s.get("data_dir", ""),
                "dirs": available_dirs(),
            })

        if path == "/api/sync/notes":
            # 批量导出全部笔记（含 updated），供桌面端下载/智能同步比较
            notes = []
            seen = set()
            try:
                for name in os.listdir(data_dir()):
                    m = NOTE_FILE_RE.match(name)
                    if not m:
                        continue
                    key = m.group(1)
                    if key in seen:
                        continue
                    seen.add(key)
                    d = read_note(key)
                    notes.append({
                        "date": key,
                        "html": d.get("html", ""),
                        "text": d.get("text", ""),
                        "updated": d.get("updated", ""),
                        "rich": d.get("rich", ""),
                    })
            except Exception:
                pass
            notes.sort(key=lambda x: (NOTE_KEY_RE.match(x["date"]).group(1),
                                      int(NOTE_KEY_RE.match(x["date"]).group(2) or 0))
                       if NOTE_KEY_RE.match(x["date"]) else (x["date"], 0), reverse=True)
            return self._send(200, {"notes": notes})

        if path == "/api/dates":
            return self._send(200, {"dates": list_dates(), "keys": list_keys()})

        if path == "/api/newnote":
            date = parse_qs(parsed.query).get("date", [""])[0]
            key = next_note_key(date)
            if not key:
                return self._send(400, {"error": "invalid date"})
            with _lock:
                if not hx_decode(hx_path(key)):
                    write_note(key, {
                        "html": "", "text": "", "updated": datetime.now().isoformat(timespec="seconds"), "rich": ""
                    })
            return self._send(200, {"key": key})

        if path == "/api/search":
            q = parse_qs(parsed.query).get("q", [""])[0]
            return self._send(200, {"results": search_notes(q)})

        if path == "/api/stickies":
            return self._send(200, read_stickies())

        if path == "/api/note":
            date = parse_qs(parsed.query).get("date", [""])[0]
            if not NOTE_KEY_RE.match(date):
                return self._send(400, {"error": "invalid date"})
            data = read_note(date)
            return self._send(200, {
                "html": data.get("html", ""),
                "text": data.get("text", ""),
                "updated": data.get("updated", ""),
            })

        if path == "/api/settings":
            return self._send(200, load_settings())

        # 静态文件：首页与 assets
        if path in ("/", "/index.html"):
            path = "/index.html"
        rel = path.lstrip("/")
        if rel and ".." not in rel:
            fp = os.path.join(STATIC_DIR, rel)
            if os.path.isfile(fp):
                ext = os.path.splitext(fp)[1].lower()
                with open(fp, "rb") as f:
                    return self._send(200, f.read(), MIME.get(ext, "application/octet-stream"))

        return self._send(404, {"error": "not found"})

    def do_POST(self):
        parsed, path = self._route()
        if not self._authorized(path):
            return self._deny(path)
        body = self._body()

        if path == "/api/login":
            token = body.get("token")
            if not ACCESS_TOKEN or not isinstance(token, str):
                return self._send(401, {"error": "unauthorized"})
            if not hmac.compare_digest(token.strip(), ACCESS_TOKEN):
                return self._send(401, {"error": "unauthorized"})
            sid = secrets.token_urlsafe(32)
            with _lock:
                SESSIONS[sid] = time.time() + SESSION_TTL
            return self._send(200, {"ok": True}, extra_headers={
                "Set-Cookie": "%s=%s; HttpOnly; SameSite=Lax; Path=/; Max-Age=%d" % (
                    SESSION_COOKIE, sid, SESSION_TTL)
            })

        if path == "/api/logout":
            sid = self._cookie(SESSION_COOKIE)
            with _lock:
                SESSIONS.pop(sid, None)
            return self._send(200, {"ok": True}, extra_headers={
                "Set-Cookie": SESSION_COOKIE + "=; HttpOnly; SameSite=Lax; Path=/; Max-Age=0"
            })

        if path == "/api/note":
            date = body.get("date", "")
            if not NOTE_KEY_RE.match(date):
                return self._send(400, {"error": "invalid date"})
            text = body.get("text", "")
            if not text:
                text = html_to_text(body.get("html", ""))
            obj = {
                "html": body.get("html", ""),
                "text": text,
                "updated": datetime.now().isoformat(timespec="seconds"),
                "rich": body.get("rich", ""),
            }
            with _lock:
                write_note(date, obj)
            return self._send(200, {"ok": True, "updated": obj["updated"]})

        if path == "/api/note/delete":
            key = body.get("key", "")
            if not NOTE_KEY_RE.match(key):
                return self._send(400, {"error": "invalid key"})
            with _lock:
                delete_note(key)
            return self._send(200, {"ok": True})

        if path == "/api/note/move":
            key = body.get("key", "")
            new_date = body.get("date", "")
            if not NOTE_KEY_RE.match(key) or not DATE_RE.match(new_date):
                return self._send(400, {"error": "invalid key or date"})
            with _lock:
                new_key = move_note(key, new_date)
            return self._send(200, {"ok": True, "key": new_key})

        if path == "/api/stickies":
            with _lock:
                updated = write_stickies(body)
            return self._send(200, {"ok": True, "updated": updated})

        if path == "/api/settings":
            if not isinstance(body, dict):
                return self._send(400, {"error": "invalid settings"})
            merged = dict(DEFAULT_SETTINGS)
            merged.update(body)
            with _lock:
                write_json(SETTINGS_FILE, merged)
            return self._send(200, {"ok": True})

        if path == "/api/data-dir":
            p = body.get("path", "")
            if not isinstance(p, str):
                return self._send(400, {"error": "invalid path"})
            p = p.strip()
            if p:
                if not os.path.isabs(p):
                    return self._send(400, {"error": "path must be absolute"})
                try:
                    os.makedirs(p, exist_ok=True)
                except Exception as ex:
                    return self._send(400, {"error": "cannot create: " + str(ex)})
            s = load_settings()
            s["data_dir"] = p
            with _lock:
                write_json(SETTINGS_FILE, s)
            return self._send(200, {"ok": True, "current": data_dir()})

        if path == "/api/sync/notes":
            # 批量导入：按 updated 时间戳比较，只接受比服务端更新的版本（避免旧数据覆盖新数据）
            notes = body.get("notes", [])
            if not isinstance(notes, list):
                return self._send(400, {"error": "invalid notes"})
            accepted = 0
            skipped = 0
            with _lock:
                for item in notes:
                    if not isinstance(item, dict):
                        continue
                    date = item.get("date", "")
                    if not DATE_RE.match(date):
                        continue
                    incoming = str(item.get("updated", "") or "")
                    fp = note_path(date)
                    old = read_note(date)
                    if incoming and old.get("updated") and incoming <= str(old.get("updated")):
                        skipped += 1
                        continue
                    obj = {
                        "html": item.get("html", ""),
                        "text": item.get("text", "") or html_to_text(item.get("html", "")),
                        "updated": incoming or datetime.now().isoformat(timespec="seconds"),
                        "rich": item.get("rich", ""),
                    }
                    write_note(date, obj)
                    accepted += 1
            return self._send(200, {"ok": True, "accepted": accepted, "skipped": skipped})

        return self._send(404, {"error": "not found"})


if hasattr(socket, "AF_UNIX"):
    class UnixHTTPServer(ThreadingHTTPServer):
        """统一网关模式：只监听 Unix Socket，不开放任何 TCP 端口。"""
        address_family = socket.AF_UNIX

        def server_bind(self):
            try:
                if os.path.exists(self.server_address):
                    os.remove(self.server_address)
            except OSError:
                pass
            super().server_bind()
            try:
                os.chmod(self.server_address, 0o666)
            except OSError:
                pass


def main():
    if GATEWAY_MODE:
        if not hasattr(socket, "AF_UNIX"):
            raise SystemExit("当前系统不支持 Unix Socket，无法以统一网关模式启动")
        sock_dir = os.path.dirname(GATEWAY_SOCKET)
        if sock_dir:
            os.makedirs(sock_dir, exist_ok=True)
        server = UnixHTTPServer(GATEWAY_SOCKET, Handler)
        print("每日速记 Web 版已启动（统一网关）: %s  数据目录: %s" % (GATEWAY_SOCKET, data_dir()), flush=True)
    else:
        port = int(os.environ.get("NOTE_PORT", "8765"))
        host = os.environ.get("NOTE_HOST", "0.0.0.0")
        server = ThreadingHTTPServer((host, port), Handler)
        print("每日速记 Web 版已启动: http://%s:%d  数据目录: %s" % (host, port, data_dir()), flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
        if GATEWAY_MODE:
            try:
                os.remove(GATEWAY_SOCKET)
            except OSError:
                pass


if __name__ == "__main__":
    main()
