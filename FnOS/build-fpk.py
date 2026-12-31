#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
构建飞牛 fnOS 原生应用包（.fpk）。

用法：
  python build-fpk.py                      # 用默认版本的 fnpack 打包（未签名测试包，包名自动加 -cs）
  python build-fpk.py --fnpack <路径>       # 指定 fnpack 可执行文件
  python build-fpk.py --key <私钥> --cert <证书>   # 用飞牛开发者证书签名（正式包，保持原包名）
  也可用环境变量 FNPACK_KEY / FNPACK_CERT 指定签名凭据

说明：所有未签名测试包都会在临时副本中把应用包名改为 `<appname>-cs`
（同步修改 manifest、desktop_applaunchname、ui/config 入口键、网关前缀、cmd 脚本与
server.py 默认网关前缀），避免与飞牛商店正式包同包名冲突；仓库源文件仍保持正式包名。

fnpack 下载（无需签名，1.2.x）：
  https://static2.fnnas.com/fnpack/fnpack-1.2.1-windows-amd64
  https://static2.fnnas.com/fnpack/fnpack-1.2.1-linux-amd64

目录结构（与 OTP-Lite 的 FnOS/ 一致）：
  FnOS/app/server/server.py   飞牛端后端（与 static/ 一起直接打包）
  FnOS/app/server/static/     前端静态文件
  FnOS/app/ui/                飞牛桌面入口配置与图标
  FnOS/cmd/、FnOS/config/     生命周期脚本与权限配置
  FnOS/manifest               应用元数据（appname / version）

流程：
  1) 从 ../WPF/app_logo.png 同步图标到 FnOS 包目录
  2) 清理 __pycache__ / *.pyc，统一文本文件为 LF 行尾，校验 PNG 图标头
  3) 读取 manifest 的 appname 与 version
  4) 调用 fnpack build 生成 <appname>.fpk
  5) 复制到 installer/每日速记_飞牛版_<version>.fpk
"""
import os
import re
import sys
import json
import shutil
import subprocess
import tempfile
import argparse

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
FPK_DIR = HERE
INSTALLER = os.path.join(ROOT, "installer")
TEST_APPNAME_SUFFIX = "-cs"  # 飞牛测试包统一包名后缀（避免与商店正式包冲突）


def sync_icons():
    """从 WPF 与前端静态资源同步应用图标到 FnOS 包目录。"""
    src_logo = os.path.join(ROOT, "WPF", "app_logo.png")
    if os.path.isfile(src_logo):
        shutil.copy2(src_logo, os.path.join(FPK_DIR, "ICON_256.PNG"))

    src_icon_small = os.path.join(FPK_DIR, "app", "server", "static", "favicon.png")
    if os.path.isfile(src_icon_small):
        shutil.copy2(src_icon_small, os.path.join(FPK_DIR, "ICON.PNG"))

    print("已同步图标到 FnOS/")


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
    src_logo = os.path.join(ROOT, "WPF", "app_logo.png")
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


def _ignore_for_staging(_dir, names):
    ignored = []
    for n in names:
        if n.endswith(".fpk") or n == "__pycache__" or n.endswith(".pyc"):
            ignored.append(n)
    return ignored


def make_test_staging(appname):
    """为未签名测试包创建临时副本，并把应用包名统一改为 <appname>-cs。

    需要同步修改的位置（参考 fnos-fpk-rename-appname 经验）：
      1. manifest: appname / desktop_applaunchname
      2. app/ui/config: .url 入口键、gatewayPrefix、url
      3. cmd/main 与 cmd/apply_open_mode: 网关前缀、/var/apps/<appname> 默认路径与入口键
      4. app/server/server.py: GATEWAY_PREFIX 默认值与注释
    源仓库文件保持不变，正式签名包仍使用原包名。
    """
    test_app = appname + TEST_APPNAME_SUFFIX
    staging = tempfile.mkdtemp(prefix="dailynote-test-fpk-")
    shutil.copytree(FPK_DIR, staging, dirs_exist_ok=True, ignore=_ignore_for_staging)

    # 1) manifest
    p = os.path.join(staging, "manifest")
    with open(p, "r", encoding="utf-8") as f:
        s = f.read()
    s = re.sub(r"(?m)^appname\s*=.*$", "appname=" + test_app, s, count=1)
    s = re.sub(r"(?m)^desktop_applaunchname\s*=.*$",
               "desktop_applaunchname=" + test_app + ".Application", s, count=1)
    s = re.sub(r"(?m)^display_name\s*=.*$", "display_name=每日速记-CS", s, count=1)
    s = s.replace("desc=每日速记", "desc=每日速记-CS", 1)
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write(s)

    # 2) app/ui/config
    p = os.path.join(staging, "app", "ui", "config")
    with open(p, "r", encoding="utf-8") as f:
        cfg = json.load(f)
    old_key = appname + ".Application"
    new_key = test_app + ".Application"
    urls = cfg.get(".url", {})
    new_urls = {}
    for k, v in urls.items():
        if k == old_key:
            k = new_key
        if isinstance(v, dict):
            if v.get("title") == "每日速记":
                v["title"] = "每日速记-CS"
            if isinstance(v.get("desc"), str) and v["desc"].startswith("每日速记"):
                v["desc"] = v["desc"].replace("每日速记", "每日速记-CS", 1)
            for field in ("gatewayPrefix", "url"):
                if isinstance(v.get(field), str):
                    v[field] = v[field].replace("/app/" + appname, "/app/" + test_app)
        new_urls[k] = v
    cfg[".url"] = new_urls
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        json.dump(cfg, f, ensure_ascii=False, indent=2)
        f.write("\n")

    # 2.1) 页面标题与顶部品牌名同步显示为测试名称，避免与正式版混淆
    p = os.path.join(staging, "app", "server", "static", "index.html")
    if os.path.isfile(p):
        with open(p, "r", encoding="utf-8") as f:
            s = f.read()
        s = s.replace('content="每日速记"', 'content="每日速记-CS"')
        s = s.replace('<title>每日速记</title>', '<title>每日速记-CS</title>')
        s = s.replace('alt="每日速记"', 'alt="每日速记-CS"')
        s = s.replace('<span class="title">每日速记</span>', '<span class="title">每日速记-CS</span>')
        s = s.replace('<h3>每日速记 Web 版</h3>', '<h3>每日速记-CS Web 版</h3>')
        s = s.replace('<h2>每日速记</h2>', '<h2>每日速记-CS</h2>')
        with open(p, "w", encoding="utf-8", newline="\n") as f:
            f.write(s)

    # 3) cmd/main 与 cmd/apply_open_mode（仅这两个脚本含包名/网关前缀）
    for rel in (os.path.join("cmd", "main"), os.path.join("cmd", "apply_open_mode")):
        p = os.path.join(staging, rel)
        with open(p, "r", encoding="utf-8") as f:
            s = f.read()
        s = s.replace(appname, test_app)
        with open(p, "w", encoding="utf-8", newline="\n") as f:
            f.write(s)
        try:
            os.chmod(p, 0o755)
        except OSError:
            pass
    # 4) server.py 仅替换网关前缀 /app/<appname> 与测试包创建人后缀（不能碰 dailynote-backup 等数据格式标识）
    p = os.path.join(staging, "app", "server", "server.py")
    with open(p, "r", encoding="utf-8") as f:
        s = f.read()
    s = s.replace("/app/" + appname, "/app/" + test_app)
    # 测试包创建人标识加 -CS 后缀（HOUXU -> HOUXU-CS），共享文件名前缀区分，避免与正式包同账号冲突
    s = s.replace('APP_CREATOR_SUFFIX = ""', 'APP_CREATOR_SUFFIX = "-CS"', 1)
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write(s)
    return staging, test_app


def build(fnpack, key=None, cert=None, official_unsigned=False):
    sync_icons()
    normalize_package()
    appname, version = read_manifest()
    key = key or os.environ.get("FNPACK_KEY", "")
    cert = cert or os.environ.get("FNPACK_CERT", "")
    if bool(key) != bool(cert):
        raise RuntimeError("签名需要同时提供私钥和证书（--key 与 --cert）")
    is_test = (not key) and (not official_unsigned)
    staging = None
    if is_test:
        staging, build_appname = make_test_staging(appname)
        build_dir = staging
        out_name = "每日速记_飞牛版_v%s%s.fpk" % (version, TEST_APPNAME_SUFFIX)
    else:
        build_appname = appname
        build_dir = FPK_DIR
        out_name = "每日速记_飞牛版_v%s.fpk" % version
    if is_test:
        mode_desc = "（未签名测试包，包名 %s）" % build_appname
    elif key:
        mode_desc = "（开发者证书签名）"
    else:
        mode_desc = "（正式包名，未签名）"
    print("打包 %s v%s ...%s" % (build_appname, version, mode_desc))
    try:
        cmd = [fnpack, "build", "--directory", build_dir]
        if key:
            cmd += ["--key", key, "--cert", cert]
        else:
            # fnpack 1.3.x 默认可能使用本机已导入的开发者证书签名；未指定凭据时必须显式 --nosign
            cmd += ["--nosign"]
        # 1.2.x 没有 --nosign 参数，默认就是未签名打包；1.3.x 如需未签名才需要额外的 --nosign
        # （这里仅在显式提供签名凭据时追加签名参数，兼容 1.2.x 官方 fnpack）
        # fnpack 产物生成在打包目录下的 <appname>.fpk；先删旧产物，避免失败时误用旧包
        built = os.path.join(build_dir, build_appname + ".fpk")
        if os.path.isfile(built):
            os.remove(built)
        proc = subprocess.run(cmd, cwd=build_dir, capture_output=True, text=True,
                              encoding="utf-8", errors="replace")
        out_text = (proc.stdout or "") + (proc.stderr or "")
        if out_text.strip():
            print(out_text.strip())
        if proc.returncode != 0 or "Packing failed" in out_text:
            raise RuntimeError("fnpack 打包失败（exit=%d）" % proc.returncode)
        if not os.path.isfile(built):
            raise RuntimeError("未找到打包产物: " + built)
        os.makedirs(INSTALLER, exist_ok=True)
        out = os.path.join(INSTALLER, out_name)
        shutil.copy2(built, out)
        print("完成: %s (%d KB)" % (out, os.path.getsize(out) // 1024))
        return out
    finally:
        if staging:
            shutil.rmtree(staging, ignore_errors=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--fnpack", default=os.environ.get("FNPACK", "fnpack"))
    ap.add_argument("--key", default=os.environ.get("FNPACK_KEY", ""))
    ap.add_argument("--cert", default=os.environ.get("FNPACK_CERT", ""))
    ap.add_argument("--official-unsigned", action="store_true",
                    help="用正式包名（不加 -cs）构建未签名正式包")
    args = ap.parse_args()
    build(args.fnpack, args.key, args.cert, args.official_unsigned)


if __name__ == "__main__":
    main()