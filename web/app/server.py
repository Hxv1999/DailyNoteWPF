#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
每日速记 Web 版后端 —— 零第三方依赖，Python 标准库实现。
数据持久化到本地 /data 卷（飞牛 NAS 挂载目录），按日期存统一加密格式 .hx 文件；
.hx = 魔数头 + XOR 混淆的 Base64 JSON，Windows 桌面端与飞牛端共用同一密钥和文件。
图片以 base64 内嵌在笔记里，避免额外文件管理。

API:
  GET  /api/dates          列出所有有内容的日期
  GET  /api/note?date=...  读取某天笔记 {html, text, updated}
  POST /api/note           保存 {date, html, text}
  POST /api/settings       保存设置 JSON
  GET  /api/settings       读取设置
  GET  /api/health         健康检查
  GET  /api/data-dir       查询当前笔记数据目录与可选目录
  POST /api/data-dir       切换笔记数据目录 {path}
  GET  /api/sync/notes     批量导出全部笔记（供桌面端下载）
  POST /api/sync/notes     批量导入笔记（供桌面端上传，按 updated 合并）
"""
import os
import json
import re
import html
import base64
import threading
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

    def _send(self, code, body, content_type="application/json; charset=utf-8"):
        if isinstance(body, (dict, list)):
            body = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def _body(self):
        try:
            length = int(self.headers.get("Content-Length", 0))
            return json.loads(self.rfile.read(length).decode("utf-8"))
        except Exception:
            return {}

    def do_GET(self):
        parsed = urlparse(self.path)
        path = parsed.path

        if path == "/api/health":
            return self._send(200, {"ok": True, "version": "1.0.9-4"})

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
        parsed = urlparse(self.path)
        path = parsed.path
        body = self._body()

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


def main():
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


if __name__ == "__main__":
    main()
