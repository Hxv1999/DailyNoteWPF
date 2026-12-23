#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
构建飞牛 fnOS 原生应用包（.fpk）。

用法：
  python build-fpk.py                      # 用默认版本的 fnpack 打包
  python build-fpk.py --fnpack <路径>       # 指定 fnpack 可执行文件
  python build-fpk.py --key <私钥> --cert <证书>   # 用飞牛开发者证书签名（fnpack 1.3.x）
  也可用环境变量 FNPACK_KEY / FNPACK_CERT 指定签名凭据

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


BINARY_EXT = (".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".fpk", ".pyc", ".gz", ".tgz", ".zip")


def normalize_package():
    """打包前清理与规范化，避免飞牛开发者中心判定“安装文件不完整”：
    1) 所有文本文件统一 LF 行尾（CRLF 会让 manifest 值带 \r、cmd 脚本 shebang 失效）
    2) 删除 __pycache__ / *.pyc 等脏文件
    3) 补齐桌面入口图标 icon_64.png / icon_128.png / icon_256.png
    """
    removed = []
    for root, dirs, files in os.walk(FPK_DIR):
        if "__pycache__" in dirs:
            shutil.rmtree(os.path.join(root, "__pycache__"))
            dirs.remove("__pycache__")
            removed.append(os.path.join(root, "__pycache__"))
        for f in files:
            full = os.path.join(root, f)
            if f.endswith(".pyc"):
                os.remove(full)
                removed.append(full)
                continue
            # 大小写不敏感：ICON.PNG / ICON_256.PNG 是二进制，绝不能做 CRLF→LF 转换
            if f.lower().endswith(BINARY_EXT):
                continue
            try:
                data = open(full, "rb").read()
            except OSError:
                continue
            if b"\r\n" in data:
                open(full, "wb").write(data.replace(b"\r\n", b"\n"))

    # 桌面入口图标：ui/config 用 images/icon_{0}.png，需要 64/128/256
    src_logo = os.path.join(ROOT, "app_logo.png")
    ui_images = os.path.join(FPK_DIR, "app", "ui", "images")
    os.makedirs(ui_images, exist_ok=True)
    try:
        from PIL import Image

        if os.path.isfile(src_logo):
            with Image.open(src_logo) as im:
                resample = getattr(Image, "Resampling", Image).LANCZOS
                base = im.convert("RGBA")
                for size, name in ((256, "icon_256.png"), (128, "icon_128.png"), (64, "icon_64.png")):
                    base.resize((size, size), resample).save(os.path.join(ui_images, name))
    except ImportError:
        pass
    # 校验所有 PNG 头部，防止图标被误当文本改写后导致平台显示不出图标
    for root, dirs, files in os.walk(FPK_DIR):
        for f in files:
            if f.lower().endswith(".png"):
                full = os.path.join(root, f)
                with open(full, "rb") as fp:
                    head = fp.read(8)
                if head != b"\x89PNG\r\n\x1a\n":
                    raise RuntimeError("图标文件已损坏，请检查: " + full)

    if removed:
        print("已清理临时文件: %d 项" % len(removed))


def read_manifest():
    with open(os.path.join(FPK_DIR, "manifest"), "r", encoding="utf-8") as f:
        text = f.read()
    appname = re.search(r"^appname\s*=\s*(\S+)", text, re.M).group(1)
    version = re.search(r"^version\s*=\s*(\S+)", text, re.M).group(1)
    return appname, version


def build(fnpack, key=None, cert=None):
    sync_code()
    normalize_package()
    appname, version = read_manifest()
    key = key or os.environ.get("FNPACK_KEY", "")
    cert = cert or os.environ.get("FNPACK_CERT", "")
    if bool(key) != bool(cert):
        raise RuntimeError("签名需要同时提供私钥和证书（--key 与 --cert）")
    print("打包 %s v%s ...%s" % (appname, version, "（开发者证书签名）" if key else "（未签名）"))
    cmd = [fnpack, "build", "--directory", FPK_DIR]
    if key:
        cmd += ["--key", key, "--cert", cert]
    else:
        cmd += ["--nosign"]
    # fnpack 产物固定生成在当前工作目录下的 <appname>.fpk；先删旧产物，避免失败时误用旧包
    built = os.path.join(FPK_DIR, appname + ".fpk")
    if os.path.isfile(built):
        os.remove(built)
    proc = subprocess.run(cmd, cwd=FPK_DIR, capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    out_text = (proc.stdout or "") + (proc.stderr or "")
    if out_text.strip():
        print(out_text.strip())
    if proc.returncode != 0 or "Packing failed" in out_text:
        raise RuntimeError("fnpack 打包失败（exit=%d）" % proc.returncode)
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
    ap.add_argument("--key", default=os.environ.get("FNPACK_KEY", ""))
    ap.add_argument("--cert", default=os.environ.get("FNPACK_CERT", ""))
    args = ap.parse_args()
    build(args.fnpack, args.key, args.cert)


if __name__ == "__main__":
    main()
