#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
每日速记 Web 版后端 —— 零第三方依赖，Python 标准库实现。
数据持久化到本地 /data 卷（飞牛 NAS 挂载目录），按日期存 .json 文件；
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
_lock = threading.Lock()

DEFAULT_SETTINGS = {
    "theme": "light",           # light / dark / system
    "paper_color": "经典",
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


def available_dirs():
    """列出 ROOT_DIR 下已有的子目录，供设置页快速选择。"""
    dirs = []
    try:
        for name in sorted(os.listdir(ROOT_DIR)):
            fp = os.path.join(ROOT_DIR, name)
            if os.path.isdir(fp) and not name.startswith("."):
                dirs.append(fp)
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


def list_dates():
    dates = []
    current = data_dir()
    for name in os.listdir(current):
        m = re.match(r"^(\d{4}-\d{2}-\d{2})\.json$", name)
        if not m:
            continue
        data = read_json(os.path.join(current, name), {})
        text = data.get("text", "")
        if text and text.strip():
            dates.append(m.group(1))
    dates.sort(reverse=True)
    return dates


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
            return self._send(200, {"ok": True, "version": "1.0.3-05"})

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
            try:
                for name in os.listdir(data_dir()):
                    m = re.match(r"^(\d{4}-\d{2}-\d{2})\.json$", name)
                    if not m:
                        continue
                    d = read_json(os.path.join(data_dir(), name), {})
                    notes.append({
                        "date": m.group(1),
                        "html": d.get("html", ""),
                        "text": d.get("text", ""),
                        "updated": d.get("updated", ""),
                    })
            except Exception:
                pass
            notes.sort(key=lambda x: x["date"], reverse=True)
            return self._send(200, {"notes": notes})

        if path == "/api/dates":
            return self._send(200, {"dates": list_dates()})

        if path == "/api/note":
            date = parse_qs(parsed.query).get("date", [""])[0]
            if not DATE_RE.match(date):
                return self._send(400, {"error": "invalid date"})
            data = read_json(note_path(date), {"html": "", "text": ""})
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
            if not DATE_RE.match(date):
                return self._send(400, {"error": "invalid date"})
            obj = {
                "html": body.get("html", ""),
                "text": body.get("text", ""),
                "updated": datetime.now().isoformat(timespec="seconds"),
            }
            with _lock:
                write_json(note_path(date), obj)
            return self._send(200, {"ok": True})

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
                    old = read_json(fp, {})
                    if incoming and old.get("updated") and incoming <= str(old.get("updated")):
                        skipped += 1
                        continue
                    obj = {
                        "html": item.get("html", ""),
                        "text": item.get("text", ""),
                        "updated": incoming or datetime.now().isoformat(timespec="seconds"),
                    }
                    write_json(fp, obj)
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
