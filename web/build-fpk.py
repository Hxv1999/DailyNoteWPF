#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
构建飞牛 fnOS 原生应用包（.fpk）。

用法：
  python build-fpk.py                      # 用默认版本的 fnpack 打包
  python build-fpk.py --fnpack <路径>       # 指定 fnpack 可执行文件

fnpack 下载（无需签名，1.2.x）：
  https://static2.fnnas.com/fnpack/fnpack-1.2.1-windows-amd64
  https://static2.fnnas.com/fnpack/fnpack-1.2.1-linux-amd64

流程：
  1) 把 web/app 的最新代码同步到 web/fpk/app/server/
  2) 读取 fpk/manifest 的 appname 与 version
  3) 调用 fnpack build 生成 <appname>.fpk
  4) 复制到 installer/每日速记_飞牛版_<version>.fpk
"""
import os
import re
import sys
import shutil
import subprocess
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
FPK_DIR = os.path.join(HERE, "fpk")
INSTALLER = os.path.join(ROOT, "installer")


def sync_code():
    """把 app/server.py 与 app/static/* 同步到 fpk 包内的 server 目录。"""
    src_server = os.path.join(HERE, "app", "server.py")
    dst_server = os.path.join(FPK_DIR, "app", "server", "server.py")
    os.makedirs(os.path.dirname(dst_server), exist_ok=True)
    shutil.copy2(src_server, dst_server)
    src_static = os.path.join(HERE, "app", "static")
    dst_static = os.path.join(FPK_DIR, "app", "server", "static")
    if os.path.isdir(dst_static):
        shutil.rmtree(dst_static)
    shutil.copytree(src_static, dst_static)

    # 同步统一图标，避免飞牛包仍使用旧图标
    src_icon_small = os.path.join(HERE, "app", "static", "favicon.png")
    for dst in (
        os.path.join(FPK_DIR, "ICON.PNG"),
        os.path.join(FPK_DIR, "app", "ui", "images", "icon_64.png"),
    ):
        if os.path.isfile(src_icon_small):
            shutil.copy2(src_icon_small, dst)

    src_icon_large = os.path.join(ROOT, "app_logo.png")
    dst_icon_large = os.path.join(FPK_DIR, "ICON_256.PNG")
    if os.path.isfile(src_icon_large):
        shutil.copy2(src_icon_large, dst_icon_large)

    dst_icon_128 = os.path.join(FPK_DIR, "app", "ui", "images", "icon_128.png")
    try:
        from PIL import Image

        if os.path.isfile(src_icon_large):
            with Image.open(src_icon_large) as im:
                resample = getattr(Image, "Resampling", Image).LANCZOS
                im.convert("RGBA").resize((128, 128), resample).save(dst_icon_128)
    except ImportError:
        # 没有 PIL 时保留 fpk 目录中已有的 icon_128.png
        pass

    print("已同步代码和图标到 fpk/")


def read_manifest():
    with open(os.path.join(FPK_DIR, "manifest"), "r", encoding="utf-8") as f:
        text = f.read()
    appname = re.search(r"^appname\s*=\s*(\S+)", text, re.M).group(1)
    version = re.search(r"^version\s*=\s*(\S+)", text, re.M).group(1)
    return appname, version


def build(fnpack):
    sync_code()
    appname, version = read_manifest()
    print("打包 %s v%s ..." % (appname, version))
    # fnpack 产物固定生成在当前工作目录下的 <appname>.fpk
    subprocess.run([fnpack, "build", "--directory", FPK_DIR], cwd=FPK_DIR, check=True)
    built = os.path.join(FPK_DIR, appname + ".fpk")
    if not os.path.isfile(built):
        raise RuntimeError("未找到打包产物: " + built)
    os.makedirs(INSTALLER, exist_ok=True)
    out = os.path.join(INSTALLER, "每日速记_飞牛版_v%s.fpk" % version)
    shutil.copy2(built, out)
    print("完成: %s (%d KB)" % (out, os.path.getsize(out) // 1024))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--fnpack", default=os.environ.get("FNPACK", "fnpack"))
    args = ap.parse_args()
    build(args.fnpack)


if __name__ == "__main__":
    main()
