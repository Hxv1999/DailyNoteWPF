# 每日速记 · 意见反馈通道配置

应用内的「意见反馈」窗口默认会打开浏览器里**已经预填好标题和内容**的 GitHub 新建 Issue 页面（用户需要登录 GitHub 才能点提交）。

要实现**用户完全不用登录 GitHub、在应用里点「提交反馈」就直接进入你的 GitHub Issues**，需要有一个持有 GitHub 令牌的中转（GitHub 官方 API 不允许匿名创建 Issue）。这里提供两种方式：

| 方式 | 适用场景 | 需要做什么 |
|---|---|---|
| 方案 A：Cloudflare Worker 中转（推荐） | 公开分发给所有用户 | 免费部署一个 Worker，把地址填进配置 |
| 方案 B：本机直连 GitHub 令牌 | 个人自用 / 内网测试 | 生成一个只读 Issues 写权限的令牌，填进配置 |

两种方式都**不会**把令牌发到前端网页或浏览器：Windows 端令牌只保存在本机配置文件；飞牛端令牌只保存在 NAS 服务端。若使用方案 A，令牌只保存在 Cloudflare Worker 服务端。

---

## 方案 A：Cloudflare Worker 中转（推荐）

### 1. 生成 GitHub 细粒度令牌

1. 打开 GitHub → 右上角头像 → **Settings** → **Developer settings** → **Personal access tokens** → **Fine-grained tokens** → **Generate new token**
2. **Repository access** 选 **Only select repositories**，只勾选 `Hxv1999/DailyNoteWPF`
3. **Repository permissions** → 找到 **Issues** → 设为 **Read and write**（`Metadata` 会自动变成 Read-only，这是必须的）
4. 设置一个过期时间（例如 1 年），点 **Generate token**，复制生成的 `github_pat_...` 令牌

> 该令牌只有这一个仓库的 Issues 读写权限，不能改代码、不能删仓库；仍请妥善保管，不要提交到代码仓库。

### 2. 部署 Worker（免费，约 2 分钟）

1. 打开 <https://dash.cloudflare.com/> → 左侧 **Workers & Pages** → **Create** → **Create Worker**
2. 名称随意，例如 `dailynote-feedback` → **Deploy**
3. 点击 **Edit code**，把本目录 `worker.js` 的全部内容粘贴进去（覆盖原内容）→ **Deploy**
4. 回到 Worker 详情 → **Settings** → **Variables and Secrets** → **Add**
   - 类型选 **Secret**，名称 `GITHUB_TOKEN`，值粘贴第 1 步生成的 `github_pat_...`
   - （可选）变量 `GITHUB_REPO` = `Hxv1999/DailyNoteWPF`（默认就是它，可不填）
   - （可选）变量 `ALLOWED_ORIGINS` = 允许的来源，逗号分隔；不填或 `*` 表示允许任意来源。Windows 桌面端和飞牛服务端请求没有 `Origin` 头，始终可以调用；如果想限制网页端来源，可以填你的飞牛访问地址（如 `https://nas.example.com`）
5. 保存后复制 Worker 地址，形如：
   `https://dailynote-feedback.你的子域.workers.dev`

浏览器打开该地址应返回：
```json
{"ok":true,"service":"dailynote-feedback-relay","repo":"Hxv1999/DailyNoteWPF"}
```

### 3. 把 Worker 地址填进应用配置

**Windows 桌面版**：新建 `%LOCALAPPDATA%\DailyNoteWPF\feedback.json`（UTF-8）：
```json
{
  "endpoint": "https://dailynote-feedback.你的子域.workers.dev",
  "repo": "Hxv1999/DailyNoteWPF"
}
```
也可以写在安装目录的 `ui.json` 里（键名用 `feedbackEndpoint`，`feedbackRepo`），但升级重装可能会覆盖 `ui.json`，推荐用 `%LOCALAPPDATA%` 下的 `feedback.json`。保存后重启每日速记。

**飞牛版**：在飞牛应用数据目录（`server.py` 的 `NOTE_DATA_DIR`，即应用的 `$TRIM_PKGVAR/data`）新建 `feedback.json`：
```json
{
  "endpoint": "https://dailynote-feedback.你的子域.workers.dev",
  "repo": "Hxv1999/DailyNoteWPF"
}
```
也可以放在 `app/server/feedback.json`（程序目录，升级会被覆盖）。保存后在飞牛应用中心重启每日速记。

### 4. 验证

打开应用 → 设置 → 关于 → 「意见反馈」：

- 弹窗顶部提示变为「填写后直接提交到作者的 GitHub Issues，无需注册或登录 GitHub……」
- 填写内容点「提交反馈」，提示「反馈已提交到 GitHub Issues（#编号）」，并出现可点击的 Issue 链接
- 到 <https://github.com/Hxv1999/DailyNoteWPF/issues> 应能看到新 Issue，标题带 `[问题反馈]` / `[功能建议]` / `[其他]` 前缀，正文包含描述、联系方式（如有）和环境信息

---

## 方案 B：本机直连 GitHub 令牌（不部署 Worker）

适合只在自己电脑 / 自己的 NAS 上使用。用户提交时由应用直接调用 GitHub API 创建 Issue。

1. 按方案 A 第 1 步生成细粒度令牌（只勾 `Hxv1999/DailyNoteWPF`，Issues: Read and write）
2. 写配置：
   - Windows：`%LOCALAPPDATA%\DailyNoteWPF\feedback.json`
     ```json
     {"token":"github_pat_你的令牌","repo":"Hxv1999/DailyNoteWPF"}
     ```
   - 飞牛：数据目录 `feedback.json`
     ```json
     {"token":"github_pat_你的令牌","repo":"Hxv1999/DailyNoteWPF"}
     ```
3. 重启应用即可。

> 注意：这种方式令牌保存在本机/NAS 上，能接触这台设备文件的人可能读到令牌。公开分发的安装包建议用方案 A，把令牌留在 Worker 服务端。

---

## 配置项说明

配置文件 `feedback.json`（或 `ui.json` 中的 `feedback*` 键）支持以下字段（环境变量优先级最高）：

| 字段 | 环境变量 | 说明 |
|---|---|---|
| `endpoint` / `feedbackEndpoint` | `DN_FEEDBACK_ENDPOINT` | Worker 中转地址，配置后优先走中转 |
| `token` / `feedbackToken` | `DN_FEEDBACK_TOKEN` | GitHub 细粒度令牌，未配 `endpoint` 时直连 GitHub API |
| `repo` / `feedbackRepo` | `DN_FEEDBACK_REPO` | 目标仓库，默认 `Hxv1999/DailyNoteWPF` |

优先级：环境变量 > 用户配置（Windows 为 `%LOCALAPPDATA%\DailyNoteWPF\feedback.json`；飞牛为数据目录 `feedback.json`）> 程序目录配置文件（Windows `ui.json`；飞牛 `app/server/feedback.json`）。

**都不配置时**：应用内反馈窗口仍然可用，点「提交反馈」会自动在浏览器打开预填好标题与正文的 GitHub 新建 Issue 页面（用户登录 GitHub 后点 Create issue 即可）；也可以一键复制反馈内容。

## 常见问题

- **提交提示「反馈通道尚未配置 GitHub 令牌」**：Worker 的 Secret `GITHUB_TOKEN` 没保存成功，或变量名不是 `GITHUB_TOKEN`。
- **提交提示 401 / 令牌无效**：令牌填错、过期或被撤销，重新生成并更新配置。
- **提交提示 403 / 权限不足**：细粒度令牌没有勾选 `Issues: Read and write`，或勾选仓库不对。
- **提交提示 404**：令牌的 Repository access 没包含 `Hxv1999/DailyNoteWPF`，或 `repo` 配置写错。
- **提交提示连接失败 / 超时**：设备或 NAS 访问 Cloudflare / GitHub 的网络不稳定，可以重试，或改配方案 B / 直接点「在 GitHub 网页提交」。
- **防刷**：Worker 内置蜜罐字段（`website`）和单实例基础限流（同 IP 每小时最多 8 条），并对标题/描述/联系方式做了长度限制；如被刷可随时在 GitHub 撤销令牌并重新生成。