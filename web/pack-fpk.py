#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""纯 Python 打包飞牛 fnOS .fpk（无需 fnpack 工具）。

格式：外层 gzip tar，包含 app.tgz（内部 gzip tar：server/ ui/ config/）、
cmd/、config/、wizard/、ICON.PNG、ICON_256.PNG、manifest。
"""
import os
import io
import re
import tarfile

HERE = os.path.dirname(os.path.abspath(__file__))
FPK_DIR = os.path.join(HERE, "fpk")
ROOT = os.path.dirname(HERE)
INSTALLER = os.path.join(ROOT, "installer")


def add_dir(tar, src_dir, arc_prefix):
    """把 src_dir 下所有文件按 arc_prefix 为根加入 tar（显式写入各级目录条目）。"""
    # 先写根目录条目（如 server、config）
    root_info = tarfile.TarInfo(arc_prefix)
    root_info.type = tarfile.DIRTYPE
    root_info.mode = 0o755
    tar.addfile(root_info)
    for root, dirs, files in os.walk(src_dir):
        dirs.sort()
        files.sort()
        for name in dirs:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, src_dir).replace("\\", "/")
            arc = arc_prefix + "/" + rel if arc_prefix else rel
            info = tarfile.TarInfo(arc)
            info.type = tarfile.DIRTYPE
            info.mode = 0o755
            tar.addfile(info)
        for name in files:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, src_dir).replace("\\", "/")
            arc = arc_prefix + "/" + rel if arc_prefix else rel
            tar.add(full, arcname=arc, recursive=False)


def build_app_tgz():
    """内部 app.tgz = server/ + ui/ + config/。"""
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz") as tar:
        add_dir(tar, os.path.join(FPK_DIR, "app", "server"), "server")
        add_dir(tar, os.path.join(FPK_DIR, "app", "ui"), "ui")
        add_dir(tar, os.path.join(FPK_DIR, "config"), "config")
    return buf.getvalue()


def main():
    with open(os.path.join(FPK_DIR, "manifest"), "r", encoding="utf-8") as f:
        text = f.read()
    version = re.search(r"^version\s*=\s*(\S+)", text, re.M).group(1)

    app_tgz = build_app_tgz()
    out_name = "每日速记_飞牛版_v%s.fpk" % version
    out_path = os.path.join(INSTALLER, out_name)
    os.makedirs(INSTALLER, exist_ok=True)

    with tarfile.open(out_path, "w:gz") as tar:
        # app.tgz
        info = tarfile.TarInfo("app.tgz")
        info.size = len(app_tgz)
        tar.addfile(info, io.BytesIO(app_tgz))
        # cmd/ config/ wizard/ 目录及文件（wizard 提供安装/配置时的打开方式选择）
        add_dir(tar, os.path.join(FPK_DIR, "cmd"), "cmd")
        add_dir(tar, os.path.join(FPK_DIR, "config"), "config")
        add_dir(tar, os.path.join(FPK_DIR, "wizard"), "wizard")
        # 图标 + manifest
        for name in ("ICON.PNG", "ICON_256.PNG", "manifest"):
            tar.add(os.path.join(FPK_DIR, name), arcname=name, recursive=False)

    print("完成: %s (%d bytes)" % (out_path, os.path.getsize(out_path)))


if __name__ == "__main__":
    main()
