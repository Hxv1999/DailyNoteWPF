# 每日速记

一款轻量便签工具，像笔记本一样每天自动打开当天的记录，支持 Word 式自动编号。提供 **Windows 桌面版**（原生亚克力）与 **Web 版**（可部署到飞牛 NAS，浏览器多端访问）。

![版本](https://img.shields.io/badge/version-v1.0.9-3-blue) ![平台](https://img.shields.io/badge/platform-Windows%2011%20%2F%20%E9%A3%9E%E7%89%9B%20NAS-brightgreen) ![技术](https://img.shields.io/badge/built%20with-WPF%20%2B%20.NET%2010-purple)

## 功能特性

- **每日一记 / 同日多篇**：每天自动打开 `yyyy-MM-dd.hx`；点侧栏「＋」可新建当天第 N 篇 `yyyy-MM-dd-N.hx`，同一天多篇并存，两端同步、搜索与日期筛选均支持。
- **日期回看**：点标题栏的日期按钮打开月历，仅有记录的日期高亮可点，支持翻月；点选即切换，随时「回到今日」。
- **Word 式自动编号**：输入 `1.` 回车生成下一个编号，删除后自动递减保持连续；多套规则同时启用、各自独立计数。
- **丰富的编号格式**：支持 `{n}` 数字、`{A}/{a}` 字母、`{C}` 中文数字、`{O}` 圈号及 `{n}.{n}` 多级编号，模板可自定义前后缀。规则可单独启用/停用。
- **编号续写与重开**：普通文字行不打断计数，跨段落可继续延续同一编号序列；隔了空行或文字后手写起始编号（如 `1.`）则另起一段重新从 1 开始。
- **空编号取消**：自动生成的编号未输入内容时再次回车，编号自动去掉并变空行（Word 式退出列表）。
- **右键继续/重开编号**：在任意条目上右键，选「继续编号」接上之前序号，或「重新开始编号」从当前行按规则起始值重新编号，后续自动顺延。
- **图片粘贴**：可直接把截图/图片粘贴进笔记，随每日文件保存，重开后仍在（自动缩放，最大 400×300）。
- **超链接**：网址、邮箱自动识别为可点击链接，点一下用系统浏览器/邮件客户端打开；右键点击链接可选「取消超链接」还原为纯文字。
- **主题化右键菜单**：圆角卡片式右键菜单，跟随浅色/深色主题。
- **双外观 + 三种配色**：类纸效果（8 种纸色）/ Win11 原生亚克力透明，均支持浅色、深色、跟随系统。
- **透明度 0%~100%**：整个界面（含卡片、导航栏）随透明度联动，实时预览所见即所得。
- **点击关闭按钮到任务栏**：可开关，开启后点标题栏 ✕ 缩到右下角托盘，双击恢复；关闭时 ✕ 直接退出（完全退出也可走托盘菜单「退出」）。标题栏另有 □ 最大化/还原按钮。
- **禁止多开**：重复启动只激活已有窗口。
- **记住窗口尺寸**：关闭时保存窗口大小、位置和最大化状态，下次打开自动恢复。
- **其他**：纯文本复制、置顶、清空确认、自定义数据目录、程序内检查更新与下载。

### 飞牛 / Web 端特性

- **多端自适应**：同一套 Web 应用适配桌面、平板与手机浏览器，飞牛桌面点击图标直接以内嵌窗口打开，不另起浏览器窗口。
- **手机端 Liquid Glass 导航**：底部液态玻璃胶囊导航（速记 / 便签 / 设置），虹彩边缘、流动高光与回弹选中指示；支持轻触震动反馈（取决于设备与浏览器）。
- **设置独立整页**：手机端点击「设置」进入独立页面，顶部沿用「每日速记」标题，与速记 / 便签页一致。
- **速记与命名便签**：速记页可按天记录、同日多篇，通过「☰ 列表」查看历史日期与日历；便签页可建多个命名便签，编辑时底部导航保持「便签」高亮。
- **本地加密与双向同步**：数据以 `.hx` 加密文件保存在 NAS 本地，与 Windows 桌面端共用格式、双向同步，不上传云端；支持深浅主题与纸张配色。

## 效果预览

| 端 | 预览 |
|---|---|
| **飞牛桌面端**（速记 / 日历筛选 / 全文搜索） | <img src="store_shots/desktop_01_notes.png" width="280" alt="飞牛桌面端速记"> <img src="store_shots/desktop_02_calendar.png" width="280" alt="日历筛选"> <img src="store_shots/desktop_03_search.png" width="280" alt="全文搜索"> |
| **飞牛手机端**（Liquid Glass 导航 / 便签 / 设置 / 深色） | <img src="store_shots/mobile_01_notes.png" width="140" alt="手机端速记"> <img src="store_shots/mobile_03_stickies.png" width="140" alt="手机端便签"> <img src="store_shots/mobile_05_settings.png" width="140" alt="手机端设置"> <img src="store_shots/mobile_06_dark_notes.png" width="140" alt="手机端深色"> |
| **平板端**（速记 / 日历 / 便签 / 深色） | <img src="store_shots/tablet_01_notes.png" width="220" alt="平板端速记"> <img src="store_shots/tablet_02_calendar.png" width="220" alt="平板端日历"> <img src="store_shots/tablet_04_stickies.png" width="220" alt="平板端便签"> |

完整截图见 [`store_shots/`](store_shots)：飞牛桌面端 5 张、手机端 7 张、平板端 5 张（含便签编辑、深色模式等）。

## 下载与安装

从 [Releases](https://github.com/Hxv1999/DailyNoteWPF/releases) 下载最新安装包 `DailyNoteWPF-Windows-<版本>-Setup.exe`（本地打包文件名 `每日速记_<版本>_安装包.exe`，内容相同），双击安装即可。

- 安装包**内置 .NET 运行时**，无需单独安装 .NET。
- 默认安装到 `%LOCALAPPDATA%\每日速记`，保证笔记与配置可写；安装过程可选创建桌面和开始菜单快捷方式。
- 卸载：控制面板 → 程序和功能 → 每日速记。

### 飞牛 NAS 版（原生应用 .fpk，推荐）

Release 中的 `DailyNoteWPF-fnos-<版本>.fpk`（本地打包文件名 `每日速记_飞牛版_v<版本>.fpk` 或 `dailynote_<版本>.fpk`，内容相同）是飞牛原生应用包，装完在飞牛桌面有图标，点击直接以内嵌窗口打开，不依赖 Docker、不拉镜像（使用系统自带 Python3 运行）。安装包已使用飞牛开发者证书签名，包内 `META-INF/` 含证书、校验清单与签名，可直接在应用中心覆盖升级。

1. 下载 `.fpk` 安装包。
2. 飞牛后台 → 应用中心 → 设置 → 手动安装应用，选择 `.fpk`（或在官方商店搜索「每日速记」安装）。
3. 装完在飞牛桌面打开「每日速记」，浏览器访问 `http://NAS的IP:8765`。

> 飞牛版与 Windows 桌面版版本号统一为 `主.次.版本线-当天序号`（x.y.z-r 形式，如 `1.0.9-3`，符合飞牛 fnpack 签名包的版本格式要求），两端显示一致。**注意飞牛应用中心的比较规则：先比前三段数值，前三段相同再比 `-` 后的数字；四段旧版 `x.y.z.N` 的第四段会被当成比同线三段版本更高**，所以存在四段存量版本（如已装 `1.0.8.9`）后，版本线必须往上走（`1.0.9-3` 起），不能再用 `1.0.8-x`。

### Web 版（Docker / Compose，备用）

Release 中的 `DailyNoteWPF-fnos-Docker-v<版本>.zip` 是 Docker 部署包，适合已习惯用 Docker 的用户。

1. 下载部署包，解压后整个文件夹上传到 NAS（如 `/vol1/1000/每日速记/`）。
2. 飞牛后台 → Docker → Compose → 新建项目，选择该文件夹，部署。
3. 浏览器访问 `http://NAS的IP:8765`。

详见 `web/部署说明.md`。飞牛版数据保存在 NAS 本地，与桌面版数据相互独立；设置里可切换数据目录，方便统一管理与备份。

## 快速上手

1. 打开程序，在空白页输入 `1.` 后按回车，开始编号。
2. 继续输入内容并回车，自动延续编号；在条目中间回车会插入编号并顺延后续。
3. 删除某条编号行，后续编号自动递减。
4. 混用 `1.`、`A.`、`①` 等不同格式，各规则独立计数；举例：手写 `1.XXXX` 回车后隔几行说明文字，再写 `2.` 回车会自动延续为 `3.`（续写）。若想另起一段重新编号，空一行后手写 `1.`，它不会再被改成 `3.`，回车顺延为 `2.`、`3.`。
5. Shift+回车为普通换行（不新增编号）。
6. 点标题栏日期（如 `12-19 ▾`）打开月历，点高亮日期切换、用 ‹ / › 翻月；「回到今日」随时返回当天。
7. 编辑区按 ↑ / ↓ 按逻辑行跳到上一行 / 下一行（自动换行的长行算一条）。
8. 在写好的编号条目上右键，可「继续编号」或「重新开始编号」；右键点击链接可「取消超链接」。
9. 直接 Ctrl+V 粘贴截图即可插入图片。
10. 点标题栏 `v1.0.9-3` 进入设置 → 外观，调整外观、配色、透明度与托盘行为；设置 → 编号维护规则。（飞牛版标题栏版本同为 v1.0.9-3）

完整说明见 [使用说明.txt](使用说明.txt)。

## 从源码构建

需要 .NET 10 SDK 与 Windows 11。

```bash
# 克隆
git clone https://github.com/Hxv1999/DailyNoteWPF.git
cd DailyNoteWPF

# 常规构建（框架依赖，需本机有 .NET 10）
dotnet build -c Release

# 自包含单文件发布（内置运行时，可独立运行）
dotnet publish -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -o publish_v103_04

# 制作安装包（需安装 Inno Setup 6，编译 setup.iss）
ISCC.exe setup.iss
```

## 数据文件

程序目录下按天生成 `yyyy-MM-dd.hx`（统一加密格式：魔数头 + XOR 混淆的 Base64 JSON，Windows 桌面版与飞牛 Web 版共用同一文件，正文与富文本都封装在内，直接打开看不到明文）。升级前已有的 `.txt` / `.json` / `.rich.xamlpkg` 会在下次保存时自动改名为 `.hxbak` 备份，内容仍可读。`.caret.json` 记录光标位置；`settings.json` 保存全部配置（外观、透明度、规则启用状态等）。可在设置的「存储」页自定义数据文件夹。未迁移的旧版纯文本笔记仍自动兼容。

## 项目结构

| 文件 | 说明 |
|------|------|
| `MainWindow.xaml / .cs` | 主窗口、富文本编辑、每日文件、自动保存、托盘 |
| `RichText.cs` | 富文本辅助：图片粘贴、超链接、编号前缀替换、XamlPackage 读写 |
| `SettingsWindow.xaml / .cs` | 分类设置界面（外观/存储/编号/关于） |
| `AutoNumber.cs` | Word 式多规则编号引擎（含继续/重开编号） |
| `Theme.cs` / `Ui.cs` | 深浅主题与 Win11 原生亚克力 |
| `Store.cs` | 配置读写与每日文件管理 |
| `UpdateService.cs` | GitHub Releases 更新检查 |
| `ConfirmWindow.xaml / .cs` | 与主界面同风格的确认框 |
| `setup.iss` | Inno Setup 安装包脚本 |

## 作者与反馈

- 作者：少年如故
- 主页：https://github.com/Hxv1999
- 仓库：https://github.com/Hxv1999/DailyNoteWPF
- 反馈：https://github.com/Hxv1999/DailyNoteWPF/issues
