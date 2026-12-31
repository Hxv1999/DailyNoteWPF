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
  GET  /api/access-key     查询当前账号的 24 位访问密钥（写入 .hx 密钥指纹，供 Windows 端填写验证）
  GET  /api/sync/notes     批量导出全部笔记（供桌面端下载）
  POST /api/sync/notes     批量导入笔记（供桌面端上传，按 updated 合并）
  POST /api/login          访问密钥登录（独立端口模式）
  POST /api/logout         退出登录
"""
import os
import io
import sys
import gzip
import json
import re
import html
import base64
import hmac
import secrets
import socket
import threading
import hashlib
import time
import copy
from datetime import datetime, timedelta
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
from urllib.parse import urlparse, parse_qs, urlencode
import urllib.request
import urllib.error

# ROOT_DIR 是配置根目录（settings.json 固定放这里，切换数据目录不会丢设置）
ROOT_DIR = os.environ.get("NOTE_DATA_DIR", "/data")
os.makedirs(ROOT_DIR, exist_ok=True)
STATIC_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "static")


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
_ctx = threading.local()


def current_user():
    """当前请求的网关用户 ID（独立端口模式为空）。"""
    return getattr(_ctx, "user", "") or ""


def current_user_name():
    """当前请求的网关用户名（X-Trim-Username）；独立端口模式为空。"""
    return getattr(_ctx, "user_name", "") or ""


# 测试包（-cs）在打包时把这里改成 "-CS"：创建人标识变为 <飞牛账号>-CS（如 HOUXU-CS），
# 共享目录里的文件名前缀变成 HOUXU-CS_<日期>.hx，与正式包同账号的 HOUXU_<日期>.hx 区分开，
# 避免测试飞牛与正式飞牛绑定同一飞牛账号、共用同一共享目录时同名文件互相覆盖冲突。
APP_CREATOR_SUFFIX = ""
APP_VERSION = "1.0.14"
FEEDBACK_DEFAULT_REPO = "Hxv1999/DailyNoteWPF"
FEEDBACK_TYPES = {"bug": "问题反馈", "feature": "功能建议", "other": "其他"}


def current_creator():
    """当前账号的创建人标识（写进 .hx 的 creator 字段，用于多账号共享文件夹隔离）。"""
    if GATEWAY_MODE:
        base = current_user_name() or current_user() or "local"
        return base + APP_CREATOR_SUFFIX
    return "local"


def safe_creator_dir(name):
    """把创建人用户名转为安全的子目录名。"""
    s = (name or "local").strip()
    s = re.sub(r'[\\/:*?"<>|\x00-\x1f]+', "_", s).strip(". ")
    return s or "local"


def settings_file():
    return os.path.join(user_root(), "settings.json")


def _safe_uid(uid):
    return hashlib.sha256(uid.encode("utf-8")).hexdigest()[:24]


def _is_scoped_path(p):
    """判断路径是否已经落在某个账号的专属子目录（.../users/<24位哈希>）内。"""
    try:
        parts = os.path.normpath(p).replace("\\", "/").split("/")
    except Exception:
        return False
    for i in range(len(parts) - 1):
        if parts[i] == "users" and re.match(r"^[0-9a-f]{24}$", parts[i + 1] or ""):
            return True
    return False


def _ensure_user_root(uid):
    """网关模式下每个 NAS 账号独立目录；首次升级时把旧共享数据迁移给第一个访问的账号。"""
    users_dir = os.path.join(ROOT_DIR, "users")
    fresh = not os.path.isdir(users_dir)
    p = os.path.join(users_dir, _safe_uid(uid))
    os.makedirs(p, exist_ok=True)
    if fresh:
        marker = os.path.join(users_dir, ".legacy_migrated")
        if not os.path.exists(marker):
            try:
                moved_any = False
                for name in os.listdir(ROOT_DIR):
                    if name == "access_token.txt" or name == "users":
                        continue
                    if not (name.endswith(".hx") or name in ("settings.json",)):
                        continue
                    src = os.path.join(ROOT_DIR, name)
                    if os.path.isfile(src) and not os.path.exists(os.path.join(p, name)):
                        with open(src, "rb") as f:
                            data = f.read()
                        with open(os.path.join(p, name), "wb") as f:
                            f.write(data)
                        moved_any = True
                with open(marker, "w", encoding="utf-8") as f:
                    f.write(uid)
            except Exception:
                pass
    return p


def _ensure_scoped_dir(base, uid):
    """用户自选的数据目录同样按账号隔离：<base>/users/<sha256(uid)[:24]>。

    这样两个飞牛账号即使选择了同一个共享目录，也各自读写自己的子目录，互相看不到内容。
    首次从旧版本（直接写在 base 下）升级时，把旧的 .hx 文件迁移给第一个访问的账号。
    """
    users_dir = os.path.join(base, "users")
    fresh = not os.path.isdir(users_dir)
    p = os.path.join(users_dir, _safe_uid(uid))
    os.makedirs(p, exist_ok=True)
    if fresh and not _is_scoped_path(base):
        marker = os.path.join(users_dir, ".legacy_migrated")
        if not os.path.exists(marker):
            try:
                for name in os.listdir(base):
                    if name == "users" or not name.endswith(".hx"):
                        continue
                    src = os.path.join(base, name)
                    if os.path.isfile(src) and not os.path.exists(os.path.join(p, name)):
                        with open(src, "rb") as f:
                            data = f.read()
                        with open(os.path.join(p, name), "wb") as f:
                            f.write(data)
                with open(marker, "w", encoding="utf-8") as f:
                    f.write(uid)
            except Exception:
                pass
    return p


def user_root():
    uid = current_user()
    if GATEWAY_MODE and uid:
        return _ensure_user_root(uid)
    return ROOT_DIR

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
    "sticky_style": "list",     # list 经典列表 / card 卡片风格（仅手机端生效）
    "app_lock_enabled": False,  # 应用锁开关
    "app_lock_salt": "",
    "app_lock_hash": "",
    "autolock_minutes": 5,      # 离开便签/速记后自动锁定分钟数（最小 1，默认 5）
    "default_font": "",         # 编辑器默认字体；空表示浏览器/系统默认
    "share_dir": "",            # 共享同步文件夹（与 Windows 同步）；留空表示不启用共享同步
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


# ===== 数据目录：账号专属默认存放区 + 共享同步文件夹 =====
# 网关模式下每个飞牛账号固定使用 ROOT_DIR/users/<账号哈希>，不可修改；
# 另可选一个共享文件夹（settings.share_dir，如飞牛同步的共享目录）：
#   <共享文件夹>/<用户名>_<原文件名>  例如 用户名_2026-12-24.hx、用户名_stickies.hx
#   直接放在所选共享文件夹（不建子目录），文件名带用户名避免多账号重名覆盖；
#   每次访问时账号专属目录与共享目录按较新覆盖较旧双向同步，仅处理 creator 一致的 .hx。
_sync_lock = threading.Lock()


def private_dir():
    """当前账号的专属数据目录（网关模式按账号隔离，不可由用户修改）。"""
    return user_root()


def _share_base():
    """共享同步文件夹根目录（仅限平台授权目录或已验证子目录；未配置/未授权返回空串）。"""
    s = load_settings()
    p = s.get("share_dir") or ""
    base = resolve_authorized_share_dir(p)
    if not base:
        return ""
    # 当前登录用户仍需对所选目录有读写权限；平台 ACL 接口不可用时回退到授权目录校验
    if not user_acl_allows(base, need_write=True):
        return ""
    return base


def share_dir():
    """共享同步文件夹本身（文件直接放在这里，文件名带用户名前缀）；未配置返回空串。"""
    return _share_base()


def shared_file_name(me, name):
    """共享文件夹内的物理文件名：<用户名>_<原名>（如 用户名_2026-12-24.hx）。"""
    return safe_creator_dir(me) + "_" + name


def _safe_shared_file(base, name):
    """返回共享目录内的安全文件路径；拒绝路径穿越、符号链接与逃逸目标。"""
    if not base or not isinstance(name, str) or not name or "\x00" in name:
        return ""
    if name in (".", "..") or "/" in name or "\\" in name or os.path.basename(name) != name:
        return ""
    p = os.path.join(base, name)
    if os.path.islink(p):
        return ""
    try:
        if os.path.dirname(os.path.realpath(p)) != base:
            return ""
    except Exception:
        return ""
    return p


def _safe_shared_subdir(base, name):
    """共享目录内的安全子目录路径；拒绝符号链接与逃逸目标。"""
    p = _safe_shared_file(base, name)
    if not p:
        return ""
    try:
        if not os.path.isdir(p) or os.path.islink(p):
            return ""
    except Exception:
        return ""
    return p


def _owned_shared_files(base, me):
    """扫描共享文件夹中属于当前账号前缀的 .hx，返回 {逻辑名: 物理路径}。"""
    prefix = safe_creator_dir(me) + "_"
    out = {}
    try:
        for fn in os.listdir(base):
            if not fn.startswith(prefix):
                continue
            logical = fn[len(prefix):]
            if _hx_name_ok(logical):
                p = _safe_shared_file(base, fn)
                if p:
                    out[logical] = p
    except Exception:
        pass
    return out


def data_dir():
    """实际读写目录：网关模式固定为账号专属目录；独立端口模式仅使用经授权校验的目录。"""
    if GATEWAY_MODE and current_user():
        return private_dir()
    base = _share_base()
    if base:
        return base
    return ROOT_DIR


def _hx_name_ok(name):
    return name in ("stickies.hx", "todos.hx") or bool(NOTE_FILE_RE.match(name or ""))


# ===== 访问密钥：每个飞牛账号独立生成 24 位强密钥（账号专属目录 sync_key.txt，明文只保存在飞牛端）=====
# .hx 文件内写入 key 字段 = sha256(KEY_SALT + ":" + 密钥) 前 32 位十六进制（指纹，不是明文）。
# Windows 端在设置里填写相同密钥后，只有指纹一致（且创建人一致）的速记 / 便签才会被识别与加载。
KEY_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789"
KEY_LEN = 24
KEY_SALT = "DailyNote.SyncKey.2026"
_key_cache = {}


def _new_access_key():
    while True:
        k = "".join(secrets.choice(KEY_ALPHABET) for _ in range(KEY_LEN))
        if any(c.isupper() for c in k) and any(c.islower() for c in k) and any(c.isdigit() for c in k):
            return k


def account_key():
    """当前账号的 24 位访问密钥：首次访问生成并保存在账号专属目录 sync_key.txt。"""
    path = os.path.join(user_root(), "sync_key.txt")
    sig = _stat_sig(path)
    hit = _key_cache.get(path)
    if hit is not None and hit[1] and hit[0] == sig:
        return hit[1]
    key = ""
    if sig is not None:
        try:
            with open(path, "r", encoding="utf-8") as f:
                key = f.read().strip()
        except Exception:
            key = ""
    if len(key) != KEY_LEN or not re.match(r"^[A-Za-z0-9]+$", key):
        key = _new_access_key()
        try:
            tmp = path + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                f.write(key + "\n")
            try:
                os.chmod(tmp, 0o600)
            except Exception:
                pass
            os.replace(tmp, path)
            sig = _stat_sig(path)
        except Exception:
            pass
    _key_cache[path] = (sig or (0, 0), key)
    return key


def key_verifier(key):
    return hashlib.sha256((KEY_SALT + ":" + (key or "")).encode("utf-8")).hexdigest()[:32]


def my_key_verifier():
    return key_verifier(account_key())


def _key_ok(obj, me=None):
    """校验 .hx 的密钥指纹：旧文件没有 key 先放行（同步时补写）；有 key 必须与本账号一致。"""
    if not isinstance(obj, dict):
        return False
    k = str(obj.get("key", "") or "").strip()
    if not k:
        return True
    return hmac.compare_digest(k, my_key_verifier())


def _owned_ok(obj, me):
    """创建人与密钥指纹都匹配当前账号（旧文件缺字段时按兼容规则放行）。"""
    return _owner_ok(_owner_of(obj), me) and _key_ok(obj, me)


def _owner_of(obj):
    return str(obj.get("creator", "") or "").strip() if isinstance(obj, dict) else ""


def _owner_ok(owner, me):
    # 旧文件没有 creator：视为首个访问账号的旧数据，读取时补写创建人。
    if not owner:
        return True
    o = owner.strip().lower()
    m = (me or "").strip().lower()
    if o == m:
        return True
    # 测试包（creator 带 -CS 后缀）兼容升级前本账号写入的无后缀文件（如 HOUXU -> HOUXU-CS）。
    # 只在当前标识带后缀时生效，正式包不会把带后缀的测试文件当作自己的。
    suf = APP_CREATOR_SUFFIX.lower()
    return bool(suf) and m == o + suf


def _stamp_meta(obj, me):
    """写入前统一补上当前账号的创建人与密钥指纹。"""
    out = dict(obj) if isinstance(obj, dict) else {}
    out["creator"] = me
    out["key"] = my_key_verifier()
    return out


def _write_hx_atomic(path, obj):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(obj))
    os.replace(tmp, path)
    _hx_invalidate(path)


# ===== 跨端同步时间戳（Lamport 逻辑时钟）=====
# Windows 与飞牛（NAS）以及手机浏览器之间可能存在时钟偏差甚至时区不一致；
# 若直接用本机 datetime.now() 生成 updated，较慢一端的修改会被判定为旧版本而被丢弃
# （表现为单向不同步：一端能同步过去，另一端改了却同步不过来）。
# 因此每次写入都基于「当前已有时间戳」取 max(now, 已有最大 + 1 秒)，保证新修改在字符串序上严格更新。
def _parse_updated(s):
    s = str(s or "").strip()
    if len(s) < 19:
        return None
    try:
        return datetime.strptime(s[:19], "%Y-%m-%dT%H:%M:%S")
    except Exception:
        return None


def _bump_updated(*candidates, base=None):
    """返回严格大于 base（默认当前时间）与所有候选时间戳的 ISO 秒级时间戳。"""
    best = (base or datetime.now()).replace(microsecond=0)
    for c in candidates:
        t = _parse_updated(c)
        if t is not None and t >= best:
            best = t + timedelta(seconds=1)
    return best.isoformat(timespec="seconds")


def _peek_hx_updated(path):
    """只读 .hx 的 updated：HXNOTE2 直接读明文头（不解密），旧格式回退解码。"""
    try:
        if not os.path.isfile(path):
            return ""
        with open(path, "r", encoding="utf-8") as f:
            lines = [ln.strip() for ln in f if ln.strip()]
        if len(lines) >= 2 and lines[0] == HX_MAGIC2:
            h = json.loads(base64.b64decode(lines[1]).decode("utf-8"))
            return str(h.get("updated", "") or "") if isinstance(h, dict) else ""
        if len(lines) >= 2 and lines[0] == HX_MAGIC:
            d = hx_decode(path)
            return str(d.get("updated", "") or "") if isinstance(d, dict) else ""
    except Exception:
        pass
    return ""


def _shared_updated(name, me=None):
    """共享同步文件夹里同篇文件（带用户名前缀）当前的 updated；未启用共享返回空串。"""
    me = me or current_creator()
    base = _share_base()
    if not base or not me:
        return ""
    return _peek_hx_updated(os.path.join(base, shared_file_name(me, name)))


def _next_note_updated(date):
    """飞牛端写入速记时的新 updated：严格大于账号目录与共享目录里已有的版本。"""
    cur = hx_decode(hx_path(date))
    prev = str(cur.get("updated", "") or "") if isinstance(cur, dict) else ""
    return _bump_updated(prev, _shared_updated(date + ".hx"))


def _merge_stickies_obj(a, b, me):
    """便签整表同步：按顶层 updated（逻辑时钟）取较新的一份，不再按 id union 合并。
    Windows 删除便签后会整表写盘并递增顶层 updated；若按 id 合并，飞牛私有目录里的旧副本
    会把已删除的便签重新加回来，造成「删除后又还原」。"""
    a_ok = isinstance(a, dict)
    b_ok = isinstance(b, dict)
    if a_ok and b_ok:
        ua = str(a.get("updated", "") or "")
        ub = str(b.get("updated", "") or "")
        pick = a if ua >= ub else b
    elif a_ok:
        pick = a
    elif b_ok:
        pick = b
    else:
        return {}
    out = dict(pick)
    out["creator"] = me
    out["key"] = my_key_verifier()
    return out


def _merge_todos_obj(a, b, me):
    """待办整表同步：与便签一致，按顶层 updated 取较新整份并盖创建人/密钥章。"""
    out = _merge_stickies_obj(a, b, me)
    if isinstance(out, dict) and "todos" not in out:
        out["todos"] = []
    return out


def _import_one(src_path, name, dst_dir, me):
    """把一份旧数据（旧共享根目录 / 旧账号子目录）合并进目标目录，返回目标是否有改动。"""
    src = hx_decode(src_path)
    if not isinstance(src, dict):
        return False
    src_owner = _owner_of(src)
    if not _owned_ok(src, me):
        return False
    dst_path = os.path.join(dst_dir, name)
    # 旧文件没有创建人：首个访问账号认领并回写源文件，避免其他账号再次认领
    if not src_owner and os.path.abspath(src_path) != os.path.abspath(dst_path):
        src = dict(src)
        src["creator"] = me
        src["key"] = my_key_verifier()
        _write_hx_atomic(src_path, src)
    dst = hx_decode(dst_path) if os.path.isfile(dst_path) else None
    if isinstance(dst, dict) and not _owned_ok(dst, me):
        return False
    dst_legacy = os.path.isfile(dst_path) and not _file_is_v2(dst_path)
    if name == "stickies.hx":
        new_obj = _merge_stickies_obj(dst, src, me)
        if new_obj != dst or dst_legacy:
            _write_hx_atomic(dst_path, new_obj)
            return True
        return False
    if name == "todos.hx":
        new_obj = _merge_todos_obj(dst, src, me)
        if new_obj != dst or dst_legacy:
            _write_hx_atomic(dst_path, new_obj)
            return True
        return False
    us = str(src.get("updated", "") or "")
    ud = str(dst.get("updated", "") or "") if isinstance(dst, dict) else ""
    if dst is None or us > ud:
        new_obj = _stamp_meta(src, me)
        if new_obj != dst or dst_legacy:
            _write_hx_atomic(dst_path, new_obj)
            return True
    return False


def _sync_pair(priv_path, target_path, name, me):
    """同步一份私有文件与共享目标文件：新的覆盖旧的，仅创建人一致。"""
    a = hx_decode(priv_path) if os.path.isfile(priv_path) else None
    b = hx_decode(target_path) if os.path.isfile(target_path) else None
    if not isinstance(a, dict):
        a = None
    if not isinstance(b, dict):
        b = None
    if a is None and b is None:
        return
    if a is not None and not _owned_ok(a, me):
        a = None
    if b is not None and not _owned_ok(b, me):
        # 共享位置被其他账号/密钥占据：绝不读写，避免越权/覆盖
        return
    legacy_a = a is not None and not _file_is_v2(priv_path)
    legacy_b = b is not None and not _file_is_v2(target_path)
    if name == "stickies.hx":
        new_obj = _merge_stickies_obj(a, b, me)
        if new_obj != a or legacy_a:
            _write_hx_atomic(priv_path, new_obj)
        if new_obj != b or legacy_b:
            _write_hx_atomic(target_path, new_obj)
        return
    if name == "todos.hx":
        new_obj = _merge_todos_obj(a, b, me)
        if new_obj != a or legacy_a:
            _write_hx_atomic(priv_path, new_obj)
        if new_obj != b or legacy_b:
            _write_hx_atomic(target_path, new_obj)
        return
    if a is not None and b is not None:
        ua = str(a.get("updated", "") or "")
        ub = str(b.get("updated", "") or "")
        if ub > ua:
            pick = b
        elif ua > ub:
            pick = a
        else:
            try:
                pick = b if os.path.getmtime(target_path) > os.path.getmtime(priv_path) else a
            except Exception:
                pick = a
    elif a is not None:
        pick = a
    else:
        pick = b
    new_obj = _stamp_meta(pick, me)
    if new_obj != a or legacy_a:
        _write_hx_atomic(priv_path, new_obj)
    if new_obj != b or legacy_b:
        _write_hx_atomic(target_path, new_obj)


_sync_meta = {}   # (uid, base, me) -> {"legacy": bool, "snap": {name: (sigPriv, sigTarget)}, "ts": float}


def sync_share(force=False):
    """账号专属目录 <-> 共享同步子目录：导入旧数据并按较新覆盖较旧双向同步。

    性能优化：读请求触发的同步 1.5 秒内节流；按 (mtime, size) 快照跳过未变更文件；
    旧目录迁移只在进程启动后首次执行一次，不再每次请求扫描。
    """
    if not GATEWAY_MODE:
        return
    uid = current_user()
    me = current_creator()
    if not uid or not me:
        return
    base = _share_base()
    if not base:
        return
    priv = private_dir()
    key = (uid, base, me, "flat")
    with _lock:
        st = _sync_meta.get(key)
        if st is None:
            st = {"legacy": False, "snap": {}, "ts": 0.0}
            _sync_meta[key] = st
        now = time.monotonic()
        if not force and st["ts"] and (now - st["ts"]) < 1.5:
            return
        os.makedirs(priv, exist_ok=True)
        if not os.path.isdir(base):
            return
        if not st["legacy"]:
            # 旧数据导入只做一次：用私有目录里的隐藏标记文件记住（重启后不再扫描旧目录）
            marker = os.path.join(priv, ".share_flat_" + hashlib.sha1(base.encode("utf-8")).hexdigest()[:8])
            if os.path.isfile(marker):
                st["legacy"] = True
            else:
                # 1) 旧版「自选数据目录」实际写在 <base>/users/<hash>，一次性迁移回账号专属目录
                users_dir = _safe_shared_subdir(base, "users")
                old_scoped = _safe_shared_subdir(users_dir, _safe_uid(uid)) if users_dir else ""
                if old_scoped and os.path.abspath(old_scoped) != os.path.abspath(priv):
                    try:
                        for name in sorted(os.listdir(old_scoped)):
                            if not _hx_name_ok(name):
                                continue
                            src = _safe_shared_file(old_scoped, name)
                            if not src:
                                continue
                            d = hx_decode(src)
                            if isinstance(d, dict) and _owned_ok(d, me):
                                _import_one(src, name, priv, me)
                                os.remove(src)
                                _hx_invalidate(src)
                    except Exception:
                        pass
                # 2) 1.0.9-13/14 的旧布局 <base>/<用户名>/*.hx：合并进账号目录后删除旧子目录文件
                old_user_dir = _safe_shared_subdir(base, safe_creator_dir(me))
                if old_user_dir:
                    try:
                        for name in sorted(os.listdir(old_user_dir)):
                            if not _hx_name_ok(name):
                                continue
                            src = _safe_shared_file(old_user_dir, name)
                            if not src:
                                continue
                            d = hx_decode(src)
                            if isinstance(d, dict) and _owned_ok(d, me):
                                _import_one(src, name, priv, me)
                                os.remove(src)
                                _hx_invalidate(src)
                        try:
                            os.rmdir(old_user_dir)
                        except Exception:
                            pass
                    except Exception:
                        pass
                # 3) 旧版直接放在共享根目录的无前缀 .hx（仅创建人一致/无创建人时导入账号目录）
                try:
                    for name in sorted(os.listdir(base)):
                        if not _hx_name_ok(name):
                            continue
                        src = _safe_shared_file(base, name)
                        if not src:
                            continue
                        _import_one(src, name, priv, me)
                except Exception:
                    pass
                try:
                    with open(marker, "w", encoding="utf-8") as f:
                        f.write(me)
                except Exception:
                    pass
                st["legacy"] = True
        # 4) 双向同步：按 updated 新覆盖旧，仅 creator 一致；未变更的文件直接跳过
        shared = _owned_shared_files(base, me)
        names = set(shared.keys())
        try:
            for name in os.listdir(priv):
                if _hx_name_ok(name):
                    names.add(name)
        except Exception:
            pass
        old_snap = st["snap"]
        new_snap = {}
        for name in sorted(names):
            p = os.path.join(priv, name)
            t = shared.get(name) or _safe_shared_file(base, shared_file_name(me, name))
            if not t:
                continue
            sig = (_stat_sig(p), _stat_sig(t))
            if old_snap.get(name) == sig:
                new_snap[name] = sig
                continue
            try:
                _sync_pair(p, t, name, me)
            except Exception:
                pass
            new_snap[name] = (_stat_sig(p), _stat_sig(t))
        st["snap"] = new_snap
        st["ts"] = time.monotonic()


def sync_share_safe(force=False):
    try:
        sync_share(force=force)
    except Exception:
        pass


def delete_shared_note(key):
    """删除当前账号在共享文件夹中的同篇笔记（防止私有删除后被同步复活）。"""
    if not GATEWAY_MODE:
        return
    base = _share_base()
    if not base or not NOTE_KEY_RE.match(key or ""):
        return
    if not user_acl_allows(base, need_write=False, need_delete=True):
        return
    me = current_creator()
    p = _safe_shared_file(base, shared_file_name(me, key + ".hx"))
    if not p:
        return
    try:
        if os.path.isfile(p):
            d = hx_decode(p)
            if d is None or _owned_ok(d, me):
                os.remove(p)
                _hx_invalidate(p)
    except Exception:
        pass


def note_path(date):
    return os.path.join(data_dir(), date + ".json")


def txt_path(date):
    return os.path.join(data_dir(), date + ".txt")


# ===== 统一格式 .hx =====
# 版本 2（HXNOTE2，当前）：用飞牛账号 24 位访问密钥派生密钥真正加密，文件内无明文笔记。
#   salt = SHA256("DailyNote.SyncSalt.2026:" + 密钥)[:16]
#   master = PBKDF2-HMAC-SHA256(密钥, salt, iter=120000, 32)
#   encKey = HMAC-SHA256(master, "DailyNote.Hx.Enc.v2")；macKey = HMAC-SHA256(master, "DailyNote.Hx.Mac.v2")
#   keystream_i = HMAC-SHA256(encKey, nonce(12B) || uint32_be(i))，与明文异或
#   tag = HMAC-SHA256(macKey, headerB64_ascii || "|" || 密文)
#   文件：HXNOTE2\n<base64(header_json)>\n<base64(密文||tag)>\n
#   header 明文仅元数据：{v, creator, key(密钥指纹), updated, kdf, iter, salt, nonce}
# 版本 1（HXNOTE1，旧版）：固定 XOR 混淆的 Base64 JSON，仅兼容读取，再写入自动升级为 HXNOTE2。
HX_MAGIC = "HXNOTE1"
HX_MAGIC2 = "HXNOTE2"
HX_KEY = b"DailyNote.HX.2026.hxnote.v1"
HX_KDF_NAME = "pbkdf2-sha256"
HX_KDF_ITER = 120000
HX_SALT_PREFIX = "DailyNote.SyncSalt.2026:"
_hx_subkey_cache = {}


def hx_path(date):
    return os.path.join(data_dir(), date + ".hx")


def _stat_sig(path):
    """文件指纹 (mtime_ns, size)，用于缓存与同步时跳过未变更文件。"""
    try:
        st = os.stat(path)
        return (st.st_mtime_ns, st.st_size)
    except OSError:
        return None


def _xor_bytes(data):
    """旧版 HXNOTE1 解码：按 HX_KEY 循环异或（大整数一次异或）。"""
    n = len(data)
    if not n:
        return b""
    key = (HX_KEY * (n // len(HX_KEY) + 1))[:n]
    return (int.from_bytes(data, "big") ^ int.from_bytes(key, "big")).to_bytes(n, "big")


def _hx_salt(key):
    return hashlib.sha256((HX_SALT_PREFIX + key).encode("utf-8")).digest()[:16]


def _hx_subkeys(key, salt, iterations):
    ck = (key, base64.b64encode(salt).decode("ascii"), iterations)
    hit = _hx_subkey_cache.get(ck)
    if hit is not None:
        return hit
    master = hashlib.pbkdf2_hmac("sha256", key.encode("utf-8"), salt, iterations, dklen=32)
    enc_key = hmac.new(master, b"DailyNote.Hx.Enc.v2", hashlib.sha256).digest()
    mac_key = hmac.new(master, b"DailyNote.Hx.Mac.v2", hashlib.sha256).digest()
    if len(_hx_subkey_cache) > 16:
        _hx_subkey_cache.clear()
    _hx_subkey_cache[ck] = (enc_key, mac_key)
    return enc_key, mac_key


def _hx_stream_xor(enc_key, nonce, data):
    """HMAC-SHA256 计数器模式流密码（加解密同函数，大整数一次异或）。"""
    n = len(data)
    if not n:
        return b""
    blocks = (n + 31) // 32
    base = hmac.new(enc_key, digestmod=hashlib.sha256)
    parts = []
    for i in range(blocks):
        h = base.copy()
        h.update(nonce)
        h.update((i & 0xFFFFFFFF).to_bytes(4, "big"))
        parts.append(h.digest())
    ks = b"".join(parts)[:n]
    return (int.from_bytes(data, "big") ^ int.from_bytes(ks, "big")).to_bytes(n, "big")


def _hx_encode_v2(obj, me):
    key = account_key()
    raw = json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    salt = _hx_salt(key)
    enc_key, mac_key = _hx_subkeys(key, salt, HX_KDF_ITER)
    nonce = os.urandom(12)
    cipher = _hx_stream_xor(enc_key, nonce, raw)
    header = {
        "v": 2,
        "creator": me or "",
        "key": key_verifier(key),
        "updated": str((obj or {}).get("updated", "") or "") if isinstance(obj, dict) else "",
        "kdf": HX_KDF_NAME,
        "iter": HX_KDF_ITER,
        "salt": base64.b64encode(salt).decode("ascii"),
        "nonce": base64.b64encode(nonce).decode("ascii"),
    }
    hb = base64.b64encode(json.dumps(header, ensure_ascii=False, separators=(",", ":")).encode("utf-8")).decode("ascii")
    tag = hmac.new(mac_key, hb.encode("ascii") + b"|" + cipher, hashlib.sha256).digest()
    return HX_MAGIC2 + "\n" + hb + "\n" + base64.b64encode(cipher + tag).decode("ascii") + "\n"


def hx_encode(obj):
    # 所有写入统一补上创建人与密钥指纹（key 字段），并用当前账号访问密钥加密
    me = current_creator()
    if isinstance(obj, dict):
        obj = _stamp_meta(obj, me)
    return _hx_encode_v2(obj, me)


# 解码缓存：path -> (stat指纹, 创建人, obj 或 None)。只读使用，调用方不得就地修改返回对象。
# 写入方写完后调用 _hx_invalidate 失效；外部同步客户端改文件则 mtime/size 变化自动失效。
_hx_cache = {}
_HX_CACHE_MAX = 64


def _hx_decode_v2(lines, me):
    """解密 HXNOTE2：先按明文头做创建人/密钥指纹快速过滤（不触发 PBKDF2），再验 MAC 解密。"""
    try:
        if len(lines) < 3:
            return None
        hb = lines[1]
        header = json.loads(base64.b64decode(hb).decode("utf-8"))
        if not isinstance(header, dict):
            return None
        if str(header.get("kdf", "") or "") != HX_KDF_NAME:
            return None
        hc = str(header.get("creator", "") or "")
        if not _owner_ok(hc, me):
            return None
        myk = account_key()
        hk = str(header.get("key", "") or "").strip()
        if not hk or not hmac.compare_digest(hk, key_verifier(myk)):
            return None
        it = int(header.get("iter", 0) or 0)
        if it < 10000 or it > 5000000:
            return None
        salt = base64.b64decode(str(header.get("salt", "") or ""))
        nonce = base64.b64decode(str(header.get("nonce", "") or ""))
        if len(salt) < 8 or len(nonce) != 12:
            return None
        body = base64.b64decode(lines[2])
        if len(body) < 32:
            return None
        cipher, tag = body[:-32], body[-32:]
        enc_key, mac_key = _hx_subkeys(myk, salt, it)
        expect = hmac.new(mac_key, hb.encode("ascii") + b"|" + cipher, hashlib.sha256).digest()
        if not hmac.compare_digest(tag, expect):
            return None
        raw = _hx_stream_xor(enc_key, nonce, cipher)
        obj = json.loads(raw.decode("utf-8"))
        return obj if isinstance(obj, dict) else None
    except Exception:
        return None


def hx_decode(path):
    me = current_creator()
    sig = _stat_sig(path)
    if sig is None:
        _hx_cache.pop(path, None)
        return None
    hit = _hx_cache.get(path)
    if hit is not None and hit[0] == sig and hit[1] == me:
        return hit[2]
    obj = None
    try:
        with open(path, "r", encoding="utf-8") as f:
            text = f.read()
        lines = [ln.strip() for ln in text.splitlines() if ln.strip()]
        if len(lines) >= 2 and lines[0] == HX_MAGIC2:
            obj = _hx_decode_v2(lines, me)
        elif len(lines) >= 2 and lines[0] == HX_MAGIC:
            enc = base64.b64decode("".join(lines[1:]))
            obj = json.loads(_xor_bytes(enc).decode("utf-8"))
            if not isinstance(obj, dict):
                obj = None
    except Exception:
        obj = None
    if len(_hx_cache) >= _HX_CACHE_MAX and path not in _hx_cache:
        try:
            _hx_cache.pop(next(iter(_hx_cache)))
        except Exception:
            pass
    _hx_cache[path] = (sig, me, obj)
    return obj


def _hx_invalidate(path):
    _hx_cache.pop(path, None)


def _file_is_v2(path):
    """文件是否已是新版加密格式 HXNOTE2（旧 HXNOTE1 同步时自动升级为加密）。"""
    try:
        with open(path, "r", encoding="utf-8") as f:
            return f.readline().strip() == HX_MAGIC2
    except Exception:
        return False


def read_hx(date):
    d = hx_decode(hx_path(date))
    if isinstance(d, dict) and not _owned_ok(d, current_creator()):
        return None
    return d


# ===== 便签（多个命名便签，与每日速记分开）：单独一个 stickies.hx，两端整体同步 =====
def stickies_path():
    return os.path.join(data_dir(), "stickies.hx")


def read_stickies():
    d = hx_decode(stickies_path())
    if not isinstance(d, dict) or not _owned_ok(d, current_creator()):
        return {"stickies": [], "updated": ""}
    items = d.get("stickies", [])
    if not isinstance(items, list):
        items = []
    clean = []
    for it in items:
        if not isinstance(it, dict):
            continue
        entry = {
            "id": str(it.get("id", "") or ""),
            "name": str(it.get("name", "") or "未命名便签"),
            "html": str(it.get("html", "") or ""),
            "text": str(it.get("text", "") or ""),
            "updated": str(it.get("updated", "") or ""),
            "pinned": bool(it.get("pinned", False)),
        }
        if it.get("locked"):
            entry["locked"] = True
            entry["cipher"] = str(it.get("cipher", "") or "")
        clean.append(entry)
    return {"stickies": clean, "updated": str(d.get("updated", "") or "")}


def verify_item_password(password, cipher):
    """验证 DNENC1 单篇加密密码（与 Windows DnCrypto / Web DNCrypto 互通），只校验 MAC。"""
    if not isinstance(password, str) or not isinstance(cipher, str) or not cipher:
        return False
    try:
        parts = cipher.split("$")
        if len(parts) != 6 or parts[0] != "DNENC1":
            return False
        iterations = int(parts[1])
        if iterations < 1 or iterations > 2000000:
            return False
        salt = base64.b64decode(parts[2])
        iv = base64.b64decode(parts[3])
        ct = base64.b64decode(parts[4])
        mac = base64.b64decode(parts[5])
        key = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, iterations, dklen=32)
        mac_key = hmac.new(key, b"dn-mac", hashlib.sha256).digest()
        expect = hmac.new(mac_key, iv + ct, hashlib.sha256).digest()
        return hmac.compare_digest(expect, mac)
    except Exception:
        return False


def _sticky_same(a, b):
    """两条便签内容是否一致（忽略 updated 时间戳）。"""
    if not isinstance(a, dict) or not isinstance(b, dict):
        return False
    for k in ("name", "html", "text", "cipher"):
        if str(a.get(k, "") or "") != str(b.get(k, "") or ""):
            return False
    return bool(a.get("locked")) == bool(b.get("locked")) and bool(a.get("pinned")) == bool(b.get("pinned"))


def write_stickies(obj):
    items = obj.get("stickies", []) if isinstance(obj, dict) else []
    if not isinstance(items, list):
        items = []
    incoming_top = str(obj.get("updated", "") or "") if isinstance(obj, dict) else ""
    clean = []
    for it in items:
        if not isinstance(it, dict):
            continue
        entry = {
            "id": str(it.get("id", "") or ""),
            "name": str(it.get("name", "") or "未命名便签"),
            "html": str(it.get("html", "") or ""),
            "text": str(it.get("text", "") or ""),
            "updated": str(it.get("updated", "") or ""),
            "pinned": bool(it.get("pinned", False)),
        }
        if it.get("locked"):
            entry["locked"] = True
            entry["cipher"] = str(it.get("cipher", "") or "")
            entry["html"] = ""
            entry["text"] = ""
        clean.append(entry)
    # 与磁盘现有便签按 id 合并/比较：没改过的条目沿用旧 updated，真正改过（或新增/删除）的
    # 条目统一分配严格递增的新时间戳（Lamport 逻辑时钟），既避免无修改时刷新时间戳触发
    # 对端无谓重载，也避免一端时钟较慢时修改被较新时间戳的旧内容覆盖。
    old_doc = read_stickies()
    old_items = old_doc.get("stickies", []) if isinstance(old_doc, dict) else []
    old_map = {}
    for e in old_items:
        if isinstance(e, dict) and e.get("id"):
            old_map[e["id"]] = e
    old_upd = str(old_doc.get("updated", "") or "") if isinstance(old_doc, dict) else ""
    cands = [old_upd, _shared_updated("stickies.hx"), incoming_top]
    for e in old_map.values():
        cands.append(str(e.get("updated", "") or ""))
    for e in clean:
        cands.append(str(e.get("updated", "") or ""))
    pending = []
    for e in clean:
        old = old_map.get(e.get("id", ""))
        if old is not None and _sticky_same(old, e):
            e["updated"] = str(old.get("updated", "") or e.get("updated", "") or "")
        else:
            pending.append(e)
    deleted = any(oid not in set(e.get("id", "") for e in clean) for oid in old_map)
    if pending or deleted:
        stamp = _bump_updated(*cands)
        for e in pending:
            e["updated"] = stamp
        data = {"stickies": clean, "updated": stamp, "creator": current_creator()}
    else:
        # 没有任何变化：不重写文件，保留原 updated
        return old_upd or incoming_top
    tmp = stickies_path() + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(data))
    os.replace(tmp, stickies_path())
    _hx_invalidate(stickies_path())
    return data["updated"]


# ===== 待办（多个待办页面，与速记/便签分开）：单独一个 todos.hx，两端整体同步 =====
def todos_path():
    return os.path.join(data_dir(), "todos.hx")


def _clean_todo_item(it, stamp=""):
    if not isinstance(it, dict):
        return None
    iid = str(it.get("id", "") or "")
    text = str(it.get("text", "") or "")
    if not iid:
        iid = "ti_" + hashlib.sha256((text + str(it.get("created", ""))).encode("utf-8")).hexdigest()[:16]
    return {
        "id": iid,
        "text": text,
        "done": bool(it.get("done", False)),
        "doneAt": str(it.get("doneAt", "") or ""),
        "remindAt": str(it.get("remindAt", "") or ""),
        "reminded": bool(it.get("reminded", False)),
        "created": str(it.get("created", "") or ""),
        "updated": str(it.get("updated", "") or stamp or ""),
    }


def _clean_todo_page(it, stamp=""):
    if not isinstance(it, dict):
        return None
    pid = str(it.get("id", "") or "")
    name = str(it.get("name", "") or "未命名待办")
    updated = str(it.get("updated", "") or stamp or "")
    if not pid:
        pid = "td_" + hashlib.sha256((name + updated).encode("utf-8")).hexdigest()[:16]
    raw_items = it.get("items", [])
    clean_items = []
    if isinstance(raw_items, list):
        for x in raw_items:
            c = _clean_todo_item(x)
            if c is not None and (c["text"].strip() or c["remindAt"] or c["done"]):
                clean_items.append(c)
    return {"id": pid, "name": name, "items": clean_items, "updated": updated}


def read_todos():
    d = hx_decode(todos_path())
    if not isinstance(d, dict) or not _owned_ok(d, current_creator()):
        return {"todos": [], "updated": ""}
    pages = d.get("todos", [])
    if not isinstance(pages, list):
        pages = []
    clean = []
    for it in pages:
        c = _clean_todo_page(it)
        if c is not None:
            clean.append(c)
    return {"todos": clean, "updated": str(d.get("updated", "") or "")}


def _todo_item_same(a, b):
    if not isinstance(a, dict) or not isinstance(b, dict):
        return False
    for k in ("text", "doneAt", "remindAt"):
        if str(a.get(k, "") or "") != str(b.get(k, "") or ""):
            return False
    return bool(a.get("done")) == bool(b.get("done")) and bool(a.get("reminded")) == bool(b.get("reminded"))


def _todo_page_same(a, b):
    if not isinstance(a, dict) or not isinstance(b, dict):
        return False
    if str(a.get("name", "") or "") != str(b.get("name", "") or ""):
        return False
    ai = a.get("items", []) or []
    bi = b.get("items", []) or []
    if len(ai) != len(bi):
        return False
    for x, y in zip(ai, bi):
        if x.get("id") != y.get("id") or not _todo_item_same(x, y):
            return False
    return True


def write_todos(obj):
    pages = obj.get("todos", []) if isinstance(obj, dict) else []
    if not isinstance(pages, list):
        pages = []
    incoming_top = str(obj.get("updated", "") or "") if isinstance(obj, dict) else ""
    clean = []
    for it in pages:
        c = _clean_todo_page(it)
        if c is not None:
            clean.append(c)
    old_doc = read_todos()
    old_pages = old_doc.get("todos", []) if isinstance(old_doc, dict) else []
    old_map = {}
    for e in old_pages:
        if isinstance(e, dict) and e.get("id"):
            old_map[e["id"]] = e
    old_upd = str(old_doc.get("updated", "") or "") if isinstance(old_doc, dict) else ""
    cands = [old_upd, _shared_updated("todos.hx"), incoming_top]
    for e in old_map.values():
        cands.append(str(e.get("updated", "") or ""))
    for e in clean:
        cands.append(str(e.get("updated", "") or ""))
    pending = []
    for e in clean:
        old = old_map.get(e.get("id", ""))
        if old is not None and _todo_page_same(old, e):
            e["updated"] = str(old.get("updated", "") or e.get("updated", "") or "")
        else:
            pending.append(e)
    deleted = any(oid not in set(e.get("id", "") for e in clean) for oid in old_map)
    if pending or deleted:
        stamp = _bump_updated(*cands)
        for e in pending:
            e["updated"] = stamp
            for item in e.get("items", []):
                item["updated"] = stamp
        data = {"todos": clean, "updated": stamp, "creator": current_creator()}
    else:
        return old_upd or incoming_top
    tmp = todos_path() + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(data))
    os.replace(tmp, todos_path())
    _hx_invalidate(todos_path())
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
    obj["creator"] = current_creator()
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
    _hx_invalidate(hx_path(date))
    backup_legacy(date)


def html_to_text(html_str):
    """contenteditable 的 HTML -> 桌面版 txt 的纯文本（每行一段）。
    图片 <img> 用 \\uFFFC 占位（与 WPF 图片段落一致），让两端纯文本也能对齐。"""
    s = html_str or ""
    s = re.sub(r"(?i)<br\s*/?>", "\n", s)
    # 音频条占位符（与图片一致，WPF 用 \uFFFC 表示嵌入媒体）
    s = re.sub(r'(?is)<span\b[^>]*class\s*=\s*"[^"]*dn-audio[^"]*"[^>]*>.*?</span>', "\ufffc", s)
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


def write_locked_note(date, cipher, updated=None):
    """保存单独加密的笔记：正文以客户端密文保存，服务端看不到明文。"""
    upd = updated or datetime.now().isoformat(timespec="seconds")
    obj = {"html": "", "text": "", "updated": upd, "rich": "", "enc": "1", "cipher": cipher,
           "creator": current_creator()}
    tmp = hx_path(date) + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(hx_encode(obj))
    os.replace(tmp, hx_path(date))
    _hx_invalidate(hx_path(date))
    backup_legacy(date)
    return upd


def read_note(date):
    """读取某天笔记：支持单独加密的笔记（返回 locked/cipher）与旧格式兼容。"""
    d = read_hx(date)
    if d is not None:
        if d.get("enc") and d.get("cipher"):
            return {
                "html": "", "text": "", "updated": d.get("updated", ""),
                "rich": "", "locked": True, "cipher": d.get("cipher", ""),
            }
        return {
            "html": d.get("html", ""),
            "text": d.get("text", ""),
            "updated": d.get("updated", ""),
            "rich": d.get("rich", ""),
            "locked": False, "cipher": "",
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
            "locked": False, "cipher": "",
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
        return {"html": html_body, "text": text, "updated": "", "locked": False, "cipher": ""}

    return {"html": "", "text": "", "updated": "", "locked": False, "cipher": ""}


TRIM_API_SOCKET = os.environ.get("NOTE_TRIM_API_SOCKET", "/var/run/trim_open_gateway_apiscope.socket")
_auth_roots_cache = {"ts": 0.0, "paths": []}
_auth_roots_lock = threading.Lock()
_acl_cache = {}
_acl_lock = threading.Lock()


def _trim_api(req, data=None):
    """调用 fnOS 开放后端 API（Unix Socket）；接口不可用时返回 None。"""
    if not GATEWAY_MODE:
        return None
    token = os.environ.get("TRIM_API_TOKEN", "").strip()
    sock_path = TRIM_API_SOCKET
    if not token or not sock_path or not os.path.exists(sock_path):
        return None
    try:
        import http.client

        class _UnixHTTPConnection(http.client.HTTPConnection):
            def connect(self):
                self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                self.sock.settimeout(self.timeout)
                self.sock.connect(sock_path)

        payload = json.dumps({
            "reqId": secrets.token_hex(8),
            "req": req,
            "appName": os.environ.get("TRIM_APPNAME", "dailynote"),
            "data": data if isinstance(data, dict) else {},
        }, ensure_ascii=False).encode("utf-8")
        conn = _UnixHTTPConnection("localhost", timeout=2)
        conn.request("POST", "/api/v1/trimapp", body=payload, headers={
            "Content-Type": "application/json",
            "Authorization": "Bearer " + token,
        })
        resp = conn.getresponse()
        raw = resp.read().decode("utf-8", "replace")
        conn.close()
        if resp.status != 200:
            return None
        obj = json.loads(raw)
        if not isinstance(obj, dict) or obj.get("code") != 0:
            return None
        return obj.get("data")
    except Exception:
        return None


def _invalidate_authorized_cache():
    with _auth_roots_lock:
        _auth_roots_cache["ts"] = 0.0
        _auth_roots_cache["paths"] = []


def authorized_dirs():
    """平台已授权给本应用的目录（只接受实际存在的绝对目录，规范化去重）。

    优先使用 fnOS 开放后端 API 查询应用共享授权路径；旧版本或无 API 时回退到
    fnOS 注入的 TRIM_DATA_ACCESSIBLE_PATHS / TRIM_DATA_SHARE_PATHS 环境变量。
    """
    now = time.monotonic()
    with _auth_roots_lock:
        if _auth_roots_cache["ts"] and (now - _auth_roots_cache["ts"]) < 2.0:
            return list(_auth_roots_cache["paths"])

    api_data = _trim_api("trim.file.getSharedAccessibleFolders", {})
    raw_paths = None
    if isinstance(api_data, dict) and isinstance(api_data.get("paths"), list):
        raw_paths = api_data.get("paths")
    if raw_paths is None:
        raw_paths = []
        for key in ("NOTE_ACCESSIBLE_DIRS", "NOTE_DATA_SHARE_PATHS"):
            raw = os.environ.get(key, "") or ""
            # os.pathsep：飞牛 Linux 为冒号，本地 Windows 为分号（避免切开 C: 盘符）
            raw_paths.extend(raw.split(os.pathsep))

    out = []
    for p in raw_paths:
        if not isinstance(p, str):
            continue
        p = p.strip()
        if not p or "\x00" in p or not os.path.isabs(p):
            continue
        try:
            real = os.path.realpath(p)
        except Exception:
            continue
        # 不允许把文件系统根目录当作共享目录
        if real == os.path.sep or not os.path.dirname(real.rstrip(os.path.sep)):
            continue
        if not os.path.isdir(real):
            continue
        if _is_scoped_path(real):
            continue
        if real not in out:
            out.append(real)

    with _auth_roots_lock:
        _auth_roots_cache["ts"] = time.monotonic()
        _auth_roots_cache["paths"] = list(out)
    return out


def _normalize_allowed_dir(raw, roots=None):
    """规范化并校验目录位于平台授权目录内，返回真实路径；未授权返回 None。"""
    if not isinstance(raw, str):
        return None
    p = raw.strip()
    if not p or "\x00" in p or not os.path.isabs(p):
        return None
    # 显式拒绝 .. 穿越（即使最终位于授权目录内也不接受）
    if any(part == ".." for part in p.replace("\\", "/").split("/")):
        return None
    try:
        real = os.path.realpath(p)
    except Exception:
        return None
    if not os.path.isdir(real):
        return None
    if _is_scoped_path(real):
        return None
    if roots is None:
        roots = authorized_dirs()
    for root in roots:
        try:
            if os.path.commonpath([root, real]) == root:
                return real
        except Exception:
            continue
    return None


def resolve_authorized_share_dir(raw):
    """共享同步目录校验：必须是平台已授权目录本身或经验证的子目录。"""
    return _normalize_allowed_dir(raw)


def current_uid_int():
    try:
        v = int(str(current_user() or "").strip())
        return v if v > 0 else None
    except Exception:
        return None


def _user_acl_check(path, need_write=True, need_delete=False):
    """调用平台文件 ACL 检查当前登录用户权限；API 不可用返回 None。"""
    if not GATEWAY_MODE or not current_user():
        return None
    uid = current_uid_int()
    if uid is None:
        return None
    data = _trim_api("trim.file.checkUserACL", {"uid": uid, "path": path})
    if isinstance(data, list) and data and isinstance(data[0], dict):
        item = data[0]
        readable = bool(item.get("readable"))
        writable = bool(item.get("writable"))
        deletable = bool(item.get("deletable"))
        return readable and (writable if need_write else True) and (deletable if need_delete else True)
    return None


def user_acl_allows(path, need_write=True, need_delete=False):
    """当前用户是否可访问共享目录；平台未提供 ACL API 时回退到目录授权校验。"""
    if not GATEWAY_MODE or not current_user():
        return True
    uid = current_user()
    key = (uid, path, bool(need_write), bool(need_delete))
    now = time.monotonic()
    with _acl_lock:
        hit = _acl_cache.get(key)
        if hit and hit[0] > now:
            val = hit[1]
            return True if val is None else bool(val)
    val = _user_acl_check(path, need_write=need_write, need_delete=need_delete)
    with _acl_lock:
        _acl_cache[key] = (now + 3.0, val)
    return True if val is None else bool(val)


def _invalidate_acl_cache():
    with _acl_lock:
        _acl_cache.clear()


def available_dirs():
    """列出可供选择的共享目录：平台授权目录本身 + 其下经验证的子目录。"""
    dirs = []

    def add(p):
        if p and p not in dirs:
            dirs.append(p)

    roots = authorized_dirs()
    for root in roots:
        add(root)
        # 最多向下扫描两层子目录，跳过符号链接与隐藏/系统目录，全部校验真实路径归属
        level = [root]
        for _depth in range(2):
            nxt = []
            for cur in level:
                if len(dirs) >= 200:
                    break
                try:
                    with os.scandir(cur) as it:
                        entries = sorted(it, key=lambda e: e.name)
                    for ent in entries:
                        if len(dirs) >= 200:
                            break
                        name = ent.name
                        if name.startswith(".") or name in ("@eaDir", "#recycle"):
                            continue
                        try:
                            if not ent.is_dir(follow_symlinks=False):
                                continue
                        except OSError:
                            continue
                        fp = os.path.join(cur, name)
                        real = _normalize_allowed_dir(fp, roots)
                        if real and real not in dirs:
                            add(real)
                            nxt.append(real)
                except Exception:
                    pass
            level = nxt
            if not level:
                break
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
    _settings_cache.pop(path, None)


def _normalize_settings(raw):
    """整理设置：旧版 data_dir 仅在位于平台授权目录内时迁移为共享目录；清除非法路径。"""
    s = dict(raw) if isinstance(raw, dict) else {}
    legacy = s.get("data_dir")
    if not s.get("share_dir") and isinstance(legacy, str) and legacy.strip():
        if not _is_scoped_path(legacy.strip()):
            s["share_dir"] = legacy.strip()
    s.pop("data_dir", None)
    merged = dict(DEFAULT_SETTINGS)
    merged.update(s)
    sd = merged.get("share_dir")
    merged["share_dir"] = (resolve_authorized_share_dir(sd) or "") if sd else ""
    return merged


_settings_cache = {}


def load_settings():
    path = settings_file()
    sig = _stat_sig(path)
    hit = _settings_cache.get(path)
    if hit is not None and hit[0] == sig:
        return copy.deepcopy(hit[1])
    s = read_json(path, None)
    merged = _normalize_settings(s)
    _settings_cache[path] = (sig, merged)
    return copy.deepcopy(merged)


# ---------- 意见反馈（免登录提交到 GitHub Issues） ----------
def _feedback_cfg_from_json(path, cfg):
    try:
        if not path or not os.path.isfile(path):
            return
        data = read_json(path, {})
        if not isinstance(data, dict):
            return
        if not cfg.get("endpoint"):
            for key in ("endpoint", "feedbackEndpoint", "feedback_endpoint"):
                v = data.get(key)
                if isinstance(v, str) and v.strip():
                    cfg["endpoint"] = v.strip()
                    break
        if not cfg.get("token"):
            for key in ("token", "feedbackToken", "feedback_token"):
                v = data.get(key)
                if isinstance(v, str) and v.strip():
                    cfg["token"] = v.strip()
                    break
        if not cfg.get("repo"):
            for key in ("repo", "feedbackRepo", "feedback_repo"):
                v = data.get(key)
                if isinstance(v, str) and v.strip():
                    cfg["repo"] = v.strip()
                    break
    except Exception:
        pass


def feedback_config():
    """反馈通道配置：环境变量 > 数据目录 feedback.json > 程序目录 feedback.json。"""
    cfg = {
        "endpoint": (os.environ.get("DN_FEEDBACK_ENDPOINT") or "").strip(),
        "token": (os.environ.get("DN_FEEDBACK_TOKEN") or "").strip(),
        "repo": (os.environ.get("DN_FEEDBACK_REPO") or "").strip(),
    }
    _feedback_cfg_from_json(os.path.join(ROOT_DIR, "feedback.json"), cfg)
    _feedback_cfg_from_json(os.path.join(os.path.dirname(os.path.abspath(__file__)), "feedback.json"), cfg)
    if not cfg.get("repo"):
        cfg["repo"] = FEEDBACK_DEFAULT_REPO
    return cfg


def _fb_clean(v, max_len):
    if not isinstance(v, str):
        return ""
    return v.replace("\r\n", "\n").replace("\x00", "").strip()[:max_len]


def feedback_full_title(kind, title, desc):
    t = _fb_clean(title, 80)
    if not t:
        first = _fb_clean(desc, 2000).split("\n")[0].strip()
        t = (first[:24] + "…") if len(first) > 24 else first
    if not t:
        t = "未填写标题"
    return ("[%s] %s" % (FEEDBACK_TYPES.get(kind, "其他"), t))[:120]


def feedback_body(kind, desc, contact, meta):
    lines = ["### 反馈类型", FEEDBACK_TYPES.get(kind, "其他"), "", "### 详细描述", desc, ""]
    if contact:
        lines += ["### 联系方式", contact, ""]
    if meta:
        lines += ["### 环境信息", "```", meta, "```", ""]
    lines += ["---", "*通过「每日速记」飞牛端内置反馈窗口提交*"]
    return "\n".join(lines)


def _feedback_via_endpoint(url, payload):
    try:
        req = urllib.request.Request(
            url,
            data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
            headers={"Content-Type": "application/json", "User-Agent": "DailyNote-FnOS-Feedback/1.0"},
            method="POST",
        )
        with urllib.request.urlopen(req, timeout=18) as resp:
            raw = resp.read().decode("utf-8", "replace")
        try:
            data = json.loads(raw)
        except Exception:
            data = None
        if isinstance(data, dict) and data.get("ok"):
            return {"ok": True, "issue_url": data.get("issue_url", ""), "issue_number": data.get("issue_number", 0), "mode": "endpoint"}
        msg = ""
        if isinstance(data, dict):
            msg = str(data.get("message") or data.get("error") or "")
        return {"ok": False, "error": msg or "反馈服务返回异常", "mode": "endpoint"}
    except urllib.error.HTTPError as e:
        msg = ""
        try:
            d = json.loads(e.read().decode("utf-8", "replace"))
            if isinstance(d, dict):
                msg = str(d.get("message") or d.get("error") or "")
        except Exception:
            pass
        return {"ok": False, "error": msg or ("反馈服务返回 HTTP %d" % e.code), "mode": "endpoint"}
    except Exception as e:
        return {"ok": False, "error": "无法连接反馈服务：%s" % e, "mode": "endpoint"}


def _feedback_via_github(repo, token, title, body):
    url = "https://api.github.com/repos/%s/issues" % repo
    data = json.dumps({"title": title, "body": body}, ensure_ascii=False).encode("utf-8")
    try:
        req = urllib.request.Request(url, data=data, method="POST", headers={
            "Authorization": "Bearer " + token,
            "Accept": "application/vnd.github+json",
            "Content-Type": "application/json",
            "User-Agent": "DailyNote-FnOS-Feedback/1.0",
            "X-GitHub-Api-Version": "2022-11-28",
        })
        with urllib.request.urlopen(req, timeout=18) as resp:
            raw = resp.read().decode("utf-8", "replace")
        j = json.loads(raw)
        return {"ok": True, "issue_url": j.get("html_url", ""), "issue_number": j.get("number", 0), "mode": "token"}
    except urllib.error.HTTPError as e:
        msg = ""
        try:
            d = json.loads(e.read().decode("utf-8", "replace"))
            if isinstance(d, dict):
                msg = str(d.get("message") or "")
        except Exception:
            pass
        friendly = {
            401: "GitHub 令牌无效或已过期",
            403: "GitHub 令牌权限不足或触发限流",
            404: "找不到仓库或令牌无权访问该仓库",
            422: "GitHub 拒绝了反馈内容",
        }.get(e.code, "GitHub 返回 HTTP %d" % e.code)
        if msg:
            friendly += "（%s）" % msg
        return {"ok": False, "error": friendly, "mode": "token"}
    except Exception as e:
        return {"ok": False, "error": "无法连接 GitHub：%s" % e, "mode": "token"}


def submit_feedback(payload):
    cfg = feedback_config()
    if not isinstance(payload, dict):
        payload = {}
    kind = payload.get("type") if payload.get("type") in FEEDBACK_TYPES else "other"
    desc = _fb_clean(payload.get("description"), 2000)
    if len(desc) < 2:
        return {"ok": False, "error": "请先填写详细描述（至少 2 个字）"}
    title = _fb_clean(payload.get("title"), 80)
    contact = _fb_clean(payload.get("contact"), 100)
    meta = _fb_clean(payload.get("meta"), 600)
    full_title = feedback_full_title(kind, title, desc)
    body = feedback_body(kind, desc, contact, meta)
    if cfg.get("endpoint"):
        return _feedback_via_endpoint(cfg["endpoint"], {
            "type": kind, "title": title, "description": desc, "contact": contact, "meta": meta, "website": "",
        })
    if cfg.get("token"):
        return _feedback_via_github(cfg["repo"], cfg["token"], full_title, body)
    return {"ok": False, "fallback": True, "error": "not_configured"}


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
            if include_empty_hx:
                keys.add(key)
            else:
                data = hx_decode(os.path.join(current, name)) or {}
                text = data.get("text", "")
                if text and text.strip():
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
            _hx_invalidate(f)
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
        _hx_invalidate(hx_path(target))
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
        # 精简日志，只记录错误；网关 Unix Socket 的 client_address 为空字符串，
        # 不能走默认 address_string()，否则 4xx/5xx 响应会因日志异常被中断。
        if args and str(args[1]).startswith(("4", "5")):
            try:
                addr = self.client_address[0] if self.client_address else "-"
                sys.stderr.write("%s - - [%s] %s\n" % (
                    addr or "-", self.log_date_time_string(), fmt % args))
            except Exception:
                pass

    def _send(self, code, body, content_type="application/json; charset=utf-8", extra_headers=None):
        if isinstance(body, (dict, list)):
            body = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            body = body.encode("utf-8")
        headers = dict(extra_headers or {})
        compressed = False
        if len(body) > 4096 and isinstance(body, (bytes, bytearray)) and \
                any(k.lower() == "content-encoding" for k in headers) is False and \
                "gzip" in (self.headers.get("Accept-Encoding") or ""):
            try:
                body = gzip.compress(body, 5)
                headers["Content-Encoding"] = "gzip"
                headers["Vary"] = "Accept-Encoding"
                compressed = True
            except Exception:
                pass
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        for k, v in headers.items():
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

    def _gateway_uname(self):
        uid = (self.headers.get("X-Trim-Userid") or "").strip()
        uname = (self.headers.get("X-Trim-Username") or "").strip()
        if GATEWAY_USER_RE.match(uid) and GATEWAY_USER_RE.match(uname):
            return uname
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
        _ctx.user = self._gateway_user() if GATEWAY_MODE else ""
        _ctx.user_name = self._gateway_uname() if GATEWAY_MODE else ""
        if not self._authorized(path):
            return self._deny(path)
        if path.startswith("/api/") and path not in ("/api/health", "/api/settings", "/api/data-dir", "/api/access-key", "/api/feedback"):
            sync_share_safe()

        if path == "/api/health":
            return self._send(200, {"ok": True, "version": APP_VERSION})

        if path == "/api/feedback":
            cfg = feedback_config()
            return self._send(200, {
                "direct": bool(cfg.get("endpoint") or cfg.get("token")),
                "repo": cfg.get("repo") or FEEDBACK_DEFAULT_REPO,
                "version": APP_VERSION,
            })

        if path == "/api/access-key":
            me = current_creator()
            return self._send(200, {
                "key": account_key(),
                "creator": me,
                "prefix": (safe_creator_dir(me) + "_") if GATEWAY_MODE else "",
                "length": KEY_LEN,
            })

        if path == "/api/data-dir":
            _invalidate_authorized_cache()
            _invalidate_acl_cache()
            s = load_settings()
            share = share_dir() or ""
            return self._send(200, {
                "current": data_dir(),
                "private": data_dir(),
                "base": share,
                "share_base": share,
                "share": share,
                "share_prefix": (safe_creator_dir(current_creator()) + "_") if GATEWAY_MODE else "",
                "creator": current_creator(),
                "scoped": bool(GATEWAY_MODE and current_user()),
                "root": ROOT_DIR,
                "path": share,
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
                        "locked": bool(d.get("locked")),
                        "cipher": d.get("cipher", ""),
                    })
            except Exception:
                pass
            notes.sort(key=lambda x: (NOTE_KEY_RE.match(x["date"]).group(1),
                                      int(NOTE_KEY_RE.match(x["date"]).group(2) or 0))
                       if NOTE_KEY_RE.match(x["date"]) else (x["date"], 0), reverse=True)
            return self._send(200, {"notes": notes})

        if path == "/api/backup/export":
            notes = []
            for key in list_keys():
                d = read_note(key)
                item = {
                    "date": key,
                    "html": d.get("html", ""),
                    "text": d.get("text", ""),
                    "updated": d.get("updated", ""),
                }
                if d.get("locked"):
                    item["locked"] = True
                    item["cipher"] = d.get("cipher", "")
                notes.append(item)
            st = read_stickies()
            td = read_todos()
            return self._send(200, {
                "format": "dailynote-backup",
                "version": 1,
                "exportedAt": datetime.now().isoformat(timespec="seconds"),
                "notes": notes,
                "stickies": st.get("stickies", []),
                "todos": td.get("todos", []),
            })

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
            sync_share_safe(force=True)
            return self._send(200, {"key": key})

        if path == "/api/search":
            q = parse_qs(parsed.query).get("q", [""])[0]
            return self._send(200, {"results": search_notes(q)})

        if path == "/api/stickies":
            return self._send(200, read_stickies())

        if path == "/api/todos":
            return self._send(200, read_todos())

        if path == "/api/note":
            date = parse_qs(parsed.query).get("date", [""])[0]
            if not NOTE_KEY_RE.match(date):
                return self._send(400, {"error": "invalid date"})
            data = read_note(date)
            return self._send(200, {
                "html": data.get("html", ""),
                "text": data.get("text", ""),
                "updated": data.get("updated", ""),
                "locked": bool(data.get("locked")),
                "cipher": data.get("cipher", ""),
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
        _ctx.user = self._gateway_user() if GATEWAY_MODE else ""
        _ctx.user_name = self._gateway_uname() if GATEWAY_MODE else ""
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
            if body.get("locked") and isinstance(body.get("cipher"), str) and body.get("cipher"):
                with _lock:
                    upd = _next_note_updated(date)
                    upd = write_locked_note(date, body["cipher"], upd)
                sync_share_safe(force=True)
                return self._send(200, {"ok": True, "updated": upd})
            text = body.get("text", "")
            if not text:
                text = html_to_text(body.get("html", ""))
            with _lock:
                upd = _next_note_updated(date)
                obj = {
                    "html": body.get("html", ""),
                    "text": text,
                    "updated": upd,
                    "rich": body.get("rich", ""),
                }
                write_note(date, obj)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "updated": obj["updated"]})

        if path == "/api/note/delete":
            key = body.get("key", "")
            if not NOTE_KEY_RE.match(key):
                return self._send(400, {"error": "invalid key"})
            nd = read_note(key)
            if nd.get("locked") and nd.get("cipher"):
                if not verify_item_password(body.get("password", ""), nd.get("cipher", "")):
                    return self._send(403, {"error": "password_required"})
            with _lock:
                delete_note(key)
            delete_shared_note(key)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True})

        if path == "/api/note/move":
            key = body.get("key", "")
            new_date = body.get("date", "")
            if not NOTE_KEY_RE.match(key) or not DATE_RE.match(new_date):
                return self._send(400, {"error": "invalid key or date"})
            with _lock:
                new_key = move_note(key, new_date)
            if new_key != key:
                delete_shared_note(key)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "key": new_key})

        if path == "/api/stickies":
            # 删除单独加密的便签必须提供正确密码（服务端校验，防止绕过前端）
            passwords = body.get("passwords") if isinstance(body, dict) else None
            if not isinstance(passwords, dict):
                passwords = {}
            incoming = body.get("stickies", []) if isinstance(body, dict) else []
            keep_ids = set(str(x.get("id", "")) for x in incoming if isinstance(x, dict))
            old_doc = read_stickies()
            for e in (old_doc.get("stickies", []) if isinstance(old_doc, dict) else []):
                if isinstance(e, dict) and e.get("id") not in keep_ids and e.get("locked") and e.get("cipher"):
                    if not verify_item_password(passwords.get(e.get("id", ""), ""), e.get("cipher", "")):
                        return self._send(403, {"error": "password_required"})
            with _lock:
                updated = write_stickies(body)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "updated": updated})

        if path == "/api/todos":
            if not isinstance(body, dict):
                return self._send(400, {"error": "invalid todos"})
            with _lock:
                updated = write_todos(body)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "updated": updated})

        if path == "/api/feedback":
            return self._send(200, submit_feedback(body))

        if path == "/api/settings":
            if not isinstance(body, dict):
                return self._send(400, {"error": "invalid settings"})
            merged = load_settings()
            # share_dir 只能通过 /api/data-dir 经平台授权目录校验后修改，禁止由此接口绕过
            incoming = {k: v for k, v in body.items()
                        if k in DEFAULT_SETTINGS and k not in ("share_dir", "data_dir")}
            merged.update(incoming)
            merged = _normalize_settings(merged)
            try:
                am = int(merged.get("autolock_minutes", 5))
            except Exception:
                am = 5
            merged["autolock_minutes"] = max(1, min(1440, am))
            with _lock:
                write_json(settings_file(), merged)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True})

        if path == "/api/data-dir":
            p = body.get("path", "")
            if not isinstance(p, str):
                return self._send(400, {"error": "invalid path"})
            p = p.strip()
            if p:
                if not os.path.isabs(p):
                    return self._send(400, {"error": "共享文件夹必须是平台授权目录下的绝对路径"})
                if _is_scoped_path(p):
                    return self._send(403, {"error": "共享文件夹不能选在账号隔离的 users 子目录中"})
                _invalidate_authorized_cache()
                _invalidate_acl_cache()
                real = resolve_authorized_share_dir(p)
                if not real:
                    return self._send(403, {"error": "未授权路径：只能选择飞牛已授权目录或其子目录，且目录需已存在"})
                if not user_acl_allows(real, need_write=True):
                    return self._send(403, {"error": "当前账号无权读写该共享文件夹"})
                p = real
            s = load_settings()
            s["share_dir"] = p
            s.pop("data_dir", None)
            with _lock:
                write_json(settings_file(), s)
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "current": data_dir(), "share": share_dir() or ""})

        if path == "/api/backup/import":
            if not isinstance(body, dict) or body.get("format") != "dailynote-backup":
                return self._send(400, {"error": "文件不是每日速记备份"})
            added = updated = skipped = 0
            with _lock:
                notes_in = body.get("notes", [])
                if not isinstance(notes_in, list):
                    notes_in = []
                for item in notes_in:
                    if not isinstance(item, dict):
                        continue
                    key = str(item.get("date", "") or "")
                    if not NOTE_KEY_RE.match(key):
                        continue
                    incoming = str(item.get("updated", "") or "")
                    exists = note_exists(key)
                    old = read_note(key) if exists else {}
                    old_upd = str(old.get("updated", "") or "")
                    if exists and incoming and old_upd and incoming <= old_upd:
                        skipped += 1
                        continue
                    if item.get("locked") and item.get("cipher"):
                        write_locked_note(key, str(item["cipher"]), incoming or None)
                    else:
                        write_note(key, {
                            "html": str(item.get("html", "") or ""),
                            "text": str(item.get("text", "") or ""),
                            "updated": incoming or datetime.now().isoformat(timespec="seconds"),
                            "rich": "",
                        })
                    if exists:
                        updated += 1
                    else:
                        added += 1
                # 便签：按 id 合并，较新的覆盖
                cur = read_stickies()
                slist = list(cur.get("stickies", []))
                changed = False
                incoming_s = body.get("stickies", [])
                if isinstance(incoming_s, list):
                    for it in incoming_s:
                        if not isinstance(it, dict):
                            continue
                        sid = str(it.get("id", "") or "")
                        if not sid:
                            sid = "st_" + hashlib.sha256(
                                (str(it.get("name", "")) + str(it.get("updated", ""))).encode("utf-8")).hexdigest()[:16]
                        entry = {
                            "id": sid,
                            "name": str(it.get("name", "") or "未命名便签"),
                            "html": str(it.get("html", "") or ""),
                            "text": str(it.get("text", "") or ""),
                            "updated": str(it.get("updated", "") or datetime.now().isoformat(timespec="seconds")),
                        }
                        if it.get("locked") and it.get("cipher"):
                            entry["locked"] = True
                            entry["cipher"] = str(it.get("cipher", ""))
                            entry["html"] = ""
                            entry["text"] = ""
                        idx = -1
                        for i, x in enumerate(slist):
                            if x.get("id") == sid:
                                idx = i
                                break
                        if idx < 0:
                            slist.append(entry)
                            changed = True
                        elif entry["updated"] >= str(slist[idx].get("updated", "") or ""):
                            slist[idx] = entry
                            changed = True
                if changed:
                    write_stickies({"stickies": slist, "updated": datetime.now().isoformat(timespec="seconds")})
                # 待办：按页面 id 合并，较新的页面覆盖
                cur_t = read_todos()
                tlist = list(cur_t.get("todos", []))
                tchanged = False
                incoming_t = body.get("todos", [])
                if isinstance(incoming_t, list):
                    for it in incoming_t:
                        page = _clean_todo_page(it)
                        if page is None:
                            continue
                        idx = -1
                        for i, x in enumerate(tlist):
                            if x.get("id") == page["id"]:
                                idx = i
                                break
                        if idx < 0:
                            tlist.append(page)
                            tchanged = True
                        elif str(page.get("updated", "") or "") >= str(tlist[idx].get("updated", "") or ""):
                            tlist[idx] = page
                            tchanged = True
                if tchanged:
                    write_todos({"todos": tlist, "updated": datetime.now().isoformat(timespec="seconds")})
            sync_share_safe(force=True)
            return self._send(200, {"ok": True, "added": added, "updated": updated, "skipped": skipped})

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
            sync_share_safe(force=True)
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
