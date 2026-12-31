# 每日速记

一款轻量便签工具，像笔记本一样每天自动打开当天的记录，支持 Word 式自动编号与独立待办提醒。提供 **Windows 桌面版**（原生亚克力）与 **Web 版**（可部署到飞牛 NAS，浏览器多端访问）。

![版本](https://img.shields.io/badge/version-v1.0.14-blue) ![平台](https://img.shields.io/badge/platform-Windows%2011%20%2F%20%E9%A3%9E%E7%89%9B%20NAS-brightgreen) ![技术](https://img.shields.io/badge/built%20with-WPF%20%2B%20.NET%2010-purple)

## 功能特性

- **每日一记 / 同日多篇**：每天自动打开 `yyyy-MM-dd.hx`；点侧栏「＋」可新建当天第 N 篇 `yyyy-MM-dd-N.hx`，同一天多篇并存，两端同步、搜索与日期筛选均支持。
- **日期回看**：点标题栏的日期按钮打开月历，仅有记录的日期高亮可点，支持翻月；点选即切换，随时「回到今日」。
- **Word 式自动编号**：输入 `1.` 回车生成下一个编号，删除后自动递减保持连续；多套规则同时启用、各自独立计数。
- **丰富的编号格式**：支持 `{n}` 数字、`{A}/{a}` 字母、`{C}` 中文数字、`{O}` 圈号及 `{n}.{n}` 多级编号，模板可自定义前后缀。规则可单独启用/停用。
- **编号续写与重开**：普通文字行不打断计数，跨段落可继续延续同一编号序列；隔了空行或文字后手写起始编号（如 `1.`）则另起一段重新从 1 开始。
- **空编号取消**：自动生成的编号未输入内容时再次回车，编号自动去掉并变空行（Word 式退出列表）。
- **右键继续/重开编号**：在任意条目上右键，选「继续编号」接上之前序号，或「重新开始编号」从当前行按规则起始值重新编号，后续自动顺延。
- **图片粘贴 / 拖入**：可直接把截图/图片粘贴进笔记，也可从资源管理器把图片文件拖进速记或便签（插入到鼠标停留的位置），随每日文件保存，重开后仍在（自动缩放，最大 400×300，单个文件最大 20MB）。
- **超链接**：网址、邮箱自动识别为可点击链接，点一下用系统浏览器/邮件客户端打开；右键点击链接可选「取消超链接」还原为纯文字。
- **主题化右键菜单**：圆角卡片式右键菜单，跟随浅色/深色主题。
- **双外观 + 三种配色**：类纸效果（8 种纸色）/ Win11 原生亚克力透明，均支持浅色、深色、跟随系统。
- **透明度 0%~100%**：整个界面（含卡片、导航栏）随透明度联动，实时预览所见即所得。
- **点击关闭按钮到任务栏**：可开关，开启后点标题栏 ✕ 缩到右下角托盘，双击恢复；关闭时 ✕ 直接退出（完全退出也可走托盘菜单「退出」）。标题栏另有 □ 最大化/还原按钮。
- **禁止多开**：重复启动只激活已有窗口。
- **记住窗口尺寸**：关闭时保存窗口大小、位置和最大化状态，下次打开自动恢复。
- **多用户隔离**：每个 Windows 账号使用独立的配置与数据目录（`DailyNotes\<用户名>`），互不可见；设置 → 存储 填写飞牛端「设置 → 数据」显示的 24 位「访问密钥」（每个飞牛账号独立生成；.hx 用该密钥派生的密钥真正加密，文件内只有密文）后，只显示并读写密钥一致的速记、便签与待办，同步账号（创建人）按密钥自动识别，并与飞牛端共享文件夹中同名（用户名_原名）文件同步。
- **应用锁与单独加密**：设置 → 安全可开启 PIN 应用锁（启动、托盘恢复、手动锁屏时需要解锁；锁屏遮罩不透明，不再透出正文）；工具栏 🔒 可给单篇速记或便签单独设置密码，与飞牛端加密格式互通。
- **离开后自动锁定**：设置 → 安全可设置离开已解锁的速记 / 便签后多久自动重新上锁（最小 1 分钟，默认 5 分钟），宽限期内重开免密、超时需重输密码。
- **数据备份**：设置 → 存储可导出 / 导入 `.dnbak` 备份（含全部速记、便签、待办与加密内容），与飞牛端备份互相通用。
- **独立待办 + 到点提醒**：侧栏「待办」与速记、便签分开，可自由创建多个待办页面；条目不带自动编号，保留完成框，勾选完成后变为实心对勾并移到「已完成」栏（取消勾选可恢复）；每条待办可设置日期与分钟级提醒时间，到点且未完成时通过托盘气泡、应用内提示与提示音通知（需保持程序运行）。数据独立保存于 `todos.hx`，随共享文件夹双向同步。
- **音频条**：工具栏 🎵 或直接把音频文件拖进速记 / 便签（单个文件最大 20MB），笔记中显示可播放、可拖动进度条的音频条。
- **Excel 纯文本粘贴**：从 Excel / WPS 表格复制多单元格后直接粘贴，按制表符分列、换行分行保存为纯文本。
- **其他**：纯文本复制、置顶、清空确认、自定义数据目录、程序内检查更新与下载。
- **可拖动导航布局**：左侧「速记笔记 / 便签笔记 / 待办事项」分组标题常驻、始终全部可见，可拖动边缘调宽、按住分组标题上下拖动换位并保存；展开的分区均分剩余高度（全部展开各 1/3，收起一个其余两个平分，收起两个剩余一个占满），拖动与展开/收起均带平滑动画。

### 飞牛 / Web 端特性

- **多端自适应**：同一套 Web 应用适配桌面、平板与手机浏览器，飞牛桌面点击图标直接以内嵌窗口打开，不另起浏览器窗口。
- **手机端玻璃质感导航**：底部玻璃质感胶囊导航（速记 / 便签 / 待办 / 设置），虹彩边缘、流动高光与回弹选中指示；支持轻触震动反馈（取决于设备与浏览器）。
- **设置独立整页**：手机端点击「设置」进入独立页面，顶部沿用「每日速记」标题，与速记 / 便签页一致。
- **速记与命名便签**：速记页可按天记录、同日多篇，通过「☰ 列表」查看历史日期与日历；便签页可建多个命名便签，编辑时底部导航保持「便签」高亮。
- **待办与提醒**：独立的待办页可自由创建多个待办页面，条目无编号、保留完成框，完成后移到「已完成」栏；可设置提醒时间，到点通过浏览器通知（需授权）、页面内提醒卡片与提示音通知（需保持页面打开）。
- **本地加密与双向同步**：数据以 `.hx` 加密文件保存在 NAS 本地，与 Windows 桌面端共用格式、双向同步，不上传云端；支持深浅主题与纸张配色。
- **账号数据隔离与共享同步**：同一台 NAS 上不同飞牛账号固定使用各自的专属存放区，互不可见；可在设置中另选共享同步文件夹（仅可从飞牛平台已授权目录及经验证子目录中选择，服务端校验真实路径归属与当前账号读写权限，拒绝未授权绝对路径且不会创建目录），文件直接放在该文件夹内、文件名带用户名前缀（如 `用户名_2026-12-24.hx`、`用户名_stickies.hx`），飞牛端按「较新覆盖较旧」与账号专属存放区双向同步。`.hx` 带 `creator` 创建人字段，仅创建人一致的文件才同步、才在 Windows 显示，多账号共用同一文件夹也不会重名覆盖。
- **应用锁 / 单独加密 / 数据备份**：设置中可开启 PIN 应用锁、导出导入 `.dnbak` 备份；单篇速记与便签可单独加密，密文与 Windows 端互通。
- **便签卡片风格与记住上次便签**：手机端设置可选经典列表 / 卡片风格（仅手机端生效，卡片内保留原文换行）；切到其它页面再返回便签会自动回到上次选中的便签。
- **音频与纯文本粘贴**：支持插入可播放、可拖动进度的音频条；从 Excel 复制多单元格按纯文本粘贴。
- **安卓软键盘优化**：手机端弹出软键盘时页面自动适配可视区域、隐藏底部玻璃导航，正文输入自动进入紧凑编辑态（收起顶栏、日期栏与格式工具栏），收起键盘后自动恢复，呼出更流畅。

## 效果预览

| 端 | 预览 |
|---|---|
| **Windows 桌面端**（速记 / 独立待办 / 便签 / 透明模式浅色·深色） | <img src="store-screenshots/windows/windows-01-main.png" width="170" alt="Windows 桌面端速记"> <img src="store-screenshots/windows/windows-02-todo.png" width="170" alt="Windows 独立待办"> <img src="store-screenshots/windows/windows-03-sticky.png" width="170" alt="Windows 便签"> <img src="store-screenshots/windows/windows-04-transparent.png" width="170" alt="Windows 透明模式浅色"> <img src="store-screenshots/windows/windows-05-transparent-dark.png" width="170" alt="Windows 透明模式深色"> |
| **飞牛桌面端**（速记 / 全文搜索 / 深色模式） | <img src="store-screenshots/desktop/desktop-01-notes.png" width="280" alt="飞牛桌面端速记"> <img src="store-screenshots/desktop/desktop-02-search.png" width="280" alt="全文搜索"> <img src="store-screenshots/desktop/desktop-04-dark.png" width="280" alt="飞牛桌面端深色模式"> |
| **飞牛手机端**（玻璃质感导航 / 便签 / 待办 / 深色） | <img src="store-screenshots/mobile/mobile-01-notes.png" width="140" alt="手机端速记"> <img src="store-screenshots/mobile/mobile-02-stickies.png" width="140" alt="手机端便签"> <img src="store-screenshots/mobile/mobile-03-todo.png" width="140" alt="手机端待办"> <img src="store-screenshots/mobile/mobile-06-dark.png" width="140" alt="手机端深色"> |
| **平板端**（速记 / 待办 / 深色 / 意见反馈） | <img src="store-screenshots/tablet/tablet-01-notes.png" width="220" alt="平板端速记"> <img src="store-screenshots/tablet/tablet-05-todo.png" width="220" alt="平板端待办"> <img src="store-screenshots/tablet/tablet-04-dark.png" width="220" alt="平板端深色"> <img src="store-screenshots/tablet/tablet-08-feedback.png" width="220" alt="平板端意见反馈"> |

完整截图见 [`store-screenshots/`](store-screenshots)：Windows 桌面端 5 张（含透明模式浅色 / 深色）、飞牛桌面端 8 张、手机端 8 张、平板端 8 张，另有 `store-screenshots/promo/` 下桌面 / 手机 / 平板各 8 张宣传效果图（共 24 张）。

## 下载与安装

从 [Releases](https://github.com/Hxv1999/DailyNoteWPF/releases) 下载最新安装包 `DailyNoteWPF-Windows-<版本>-Setup.exe`（本地打包文件名 `每日速记_<版本>_安装包.exe`，内容相同），双击安装即可。

- 安装包**内置 .NET 运行时**，无需单独安装 .NET。
- 默认安装到 `%LOCALAPPDATA%\每日速记`，保证笔记与配置可写；安装过程可选创建桌面和开始菜单快捷方式。
- 卸载：控制面板 → 程序和功能 → 每日速记。

### 飞牛 NAS 版（官方商店 / 原生应用 .fpk，推荐）

**v1.0.9-5 起已在飞牛官方商店上架**，安装与后续更新直接在飞牛应用中心搜索「每日速记」即可。商店审核上架通常晚于 GitHub 发布，若商店暂未搜到或还不是最新版，可从 [Releases](https://github.com/Hxv1999/DailyNoteWPF/releases) 下载 `DailyNoteWPF-fnos-<版本>.fpk`（本地打包文件名 `每日速记_飞牛版_v<版本>.fpk` 或 `dailynote_<版本>.fpk`，内容相同）手动安装。

安装包使用飞牛开发者证书签名，包内 `META-INF/` 含证书、校验清单与签名，安装后在飞牛桌面有图标，点击直接以内嵌窗口打开，不依赖 Docker、不拉镜像（使用系统自带 Python3 运行），后续可在商店内覆盖升级。

**v1.0.9-5 起接入飞牛统一网关**：后端只监听本地 Unix Socket，不再开放 `:8765` 独立端口；必须先登录 NAS 才能打开和读写笔记，访问地址为 `http://NAS的IP/app/dailynote`（或直接点飞牛桌面图标）。需 fnOS 1.1.3100 及以上。

1. 推荐：飞牛后台 → 应用中心 → 搜索「每日速记」→ 安装 / 更新。
2. 备选（商店审核中）：下载 `.fpk`，飞牛后台 → 应用中心 → 设置 → 手动安装应用，选择 `.fpk`。
3. 装完在飞牛桌面打开「每日速记」，无需再输入地址或单独密码（复用 NAS 登录态）。

> 飞牛版与 Windows 桌面版版本号统一为 `主.次.版本线-当天序号`（`x.y.z` 或 `x.y.z-r` 形式，如 `1.0.11`、`1.0.10-7`，符合飞牛 fnpack 签名包的版本格式要求），两端显示一致。**注意飞牛应用中心的比较规则：先比前三段数值，前三段相同再比 `-` 后的数字；四段旧版 `x.y.z.N` 的第四段会被当成比同线三段版本更高**，所以存在四段存量版本（如已装 `1.0.8.9`）后，版本线必须往上走（`1.0.9-5` 起），不能再用 `1.0.8-x`。

### Web 版（Docker / Compose，备用）

Release 中的 `DailyNoteWPF-fnos-Docker-v<版本>.zip` 是 Docker 部署包，适合已习惯用 Docker 的用户。

1. 下载部署包，解压后整个文件夹上传到 NAS（如 `/vol1/1000/每日速记/`）。
2. 飞牛后台 → Docker → Compose → 新建项目，选择该文件夹，部署。
3. 浏览器访问 `http://NAS的IP:8765`，首次打开输入数据目录生成的 `access_token.txt` 访问密钥（也可在 `docker-compose.yml` 中用 `NOTE_ACCESS_TOKEN` 预设）。独立端口模式已启用访问密钥 + HttpOnly Cookie 鉴权，未登录无法读写笔记。

详见 [`FnOS/README.md`](FnOS/README.md)。飞牛版数据以 `.hx` 加密保存在 NAS 本地，与桌面版格式一致。每个飞牛账号使用独立的默认存放区（固定不可修改）；在飞牛设置 → 数据里选择「共享同步文件夹」后，飞牛端会在所选文件夹内以 `<用户名>_<原文件名>.hx` 命名（如 `用户名_2026-12-24.hx`、`用户名_stickies.hx`）自动双向同步，Windows 端在设置里把数据目录指向该共享文件夹并填写本账号的 24 位「访问密钥」（点「验证密钥」自动识别同步账号 / 创建人）即可：只读写该前缀且密钥指纹、创建人都一致的内容；文件以访问密钥加密（HXNOTE2），密钥不一致无法解密、不显示、不写入。

## 快速上手

1. 打开程序，在空白页输入 `1.` 后按回车，开始编号。
2. 继续输入内容并回车，自动延续编号；在条目中间回车会插入编号并顺延后续。
3. 删除某条编号行，后续编号自动递减。
4. 混用 `1.`、`A.`、`①` 等不同格式，各规则独立计数；举例：手写 `1.XXXX` 回车后隔几行说明文字，再写 `2.` 回车会自动延续为 `3.`（续写）。若想另起一段重新编号，空一行后手写 `1.`，它不会再被改成 `3.`，回车顺延为 `2.`、`3.`。
5. Shift+回车为普通换行（不新增编号）。
6. 点标题栏日期（如 `12-19 ▾`）打开月历，点高亮日期切换、用 ‹ / › 翻月；「回到今日」随时返回当天。
7. 编辑区按 ↑ / ↓ 按逻辑行跳到上一行 / 下一行（自动换行的长行算一条）。
8. 在写好的编号条目上右键，可「继续编号」或「重新开始编号」；右键点击链接可「取消超链接」。
9. 直接 Ctrl+V 粘贴截图或把图片文件拖进编辑区即可插入图片；从 Excel 复制多单元格也会按纯文本粘贴。
10. 点工具栏 🎵 选择音频文件，或直接把音频文件拖进编辑区插入音频条；点 🔒 可给当前速记或便签单独加密。
11. 点标题栏 `v1.0.14` 进入设置 → 外观，调整外观、配色、透明度与托盘行为；设置 → 安全配置应用锁，设置 → 存储导出 / 导入备份，设置 → 编号维护规则。（飞牛版标题栏版本同为 v1.0.14）

完整说明见 [使用说明.txt](WPF/使用说明.txt)。

## 项目结构

```
DailyNoteWPF/
├── WPF/                 Windows 桌面端源码（WPF / .NET 10）
├── FnOS/                飞牛 fnOS 原生端与 Docker 版源码（后端、前端、fpk 打包、部署说明）
├── store-screenshots/   商店与文档截图（windows / desktop / mobile / tablet）
├── app.ico              仓库图标
└── README.md
```

| 路径 | 说明 |
|------|------|
| `WPF/MainWindow.xaml / .cs` | 主窗口、富文本编辑、每日文件、便签、独立待办、自动保存、托盘 |
| `WPF/TodoReminderDialog.xaml / .cs` | 待办到点提醒弹窗 |
| `WPF/RichText.cs` | 富文本辅助：图片粘贴、超链接、编号前缀替换、XamlPackage 读写 |
| `WPF/SettingsWindow.xaml / .cs` | 分类设置界面（外观/存储/编号/关于） |
| `WPF/AutoNumber.cs` | Word 式多规则编号引擎（含继续/重开编号） |
| `WPF/Theme.cs` / `WPF/Ui.cs` | 深浅主题与 Win11 原生亚克力 |
| `WPF/Store.cs` | 配置读写与每日文件管理 |
| `WPF/UpdateService.cs` | GitHub Releases 更新检查 |
| `WPF/ConfirmWindow.xaml / .cs` | 与主界面同风格的确认框 |
| `WPF/setup.iss` | Inno Setup 安装包脚本（输出到 `installer/`） |
| `FnOS/app/server/server.py` | 飞牛端后端（统一网关鉴权、账号隔离、加密与同步） |
| `FnOS/app/server/static/` | 飞牛端前端页面与资源 |
| `FnOS/app/ui/`、`FnOS/cmd/`、`FnOS/config/`、`FnOS/manifest` | 飞牛 fnOS 应用入口、生命周期脚本、权限与元数据 |
| `FnOS/build-fpk.py` / `FnOS/pack-fpk.py` | `.fpk` 打包脚本（fnpack / 纯 Python 备用） |
| `FnOS/Dockerfile` / `FnOS/docker-compose.yml` | Docker / Compose 部署文件 |
| `FnOS/README.md` | 飞牛 NAS 部署说明 |

## 从源码构建

Windows 端源码位于 [`WPF/`](WPF/)，需要 .NET 10 SDK 与 Windows 11：

```bat
git clone https://github.com/Hxv1999/DailyNoteWPF.git
cd DailyNoteWPF\WPF

# 常规构建（框架依赖，需本机有 .NET 10）
dotnet build -c Release

# 自包含单文件发布（内置运行时，可独立运行）
dotnet publish -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -o publish_v104

# 制作安装包（需安装 Inno Setup 6，编译 setup.iss；输出到仓库根目录 installer/）
ISCC.exe setup.iss
```

飞牛端源码位于 [`FnOS/`](FnOS/)，`.fpk` 打包执行 `python FnOS/build-fpk.py`（产物输出到仓库根目录 `installer/`），Docker 与手动部署见 [`FnOS/README.md`](FnOS/README.md)。

## 数据文件

程序目录下按天生成 `yyyy-MM-dd.hx`（统一格式 .hx：HXNOTE2 用访问密钥派生的密钥真正加密，文件内只有密文和明文头元数据；未配置密钥时兼容旧版 HXNOTE1 固定 XOR 编码；Windows 与飞牛 Web 共用同一文件，直接打开看不到明文）；便签保存为 `stickies.hx`，独立待办保存为 `todos.hx`，均按创建人前缀命名并随共享文件夹双向同步。升级前已有的 `.txt` / `.json` / `.rich.xamlpkg` 会在下次保存时自动改名为 `.hxbak` 备份，内容仍可读。`.caret.json` 记录光标位置；`settings.json` 保存全部配置（外观、透明度、规则启用状态等）。可在设置的「存储」页自定义数据文件夹，并填写飞牛端显示的 24 位「访问密钥」以启用创建人与密钥隔离（密钥不一致无法解密、不识别、不加载）。未迁移的旧版纯文本笔记仍自动兼容。

## 作者与反馈

- 作者：少年如故
- 主页：https://github.com/Hxv1999
- 仓库：https://github.com/Hxv1999/DailyNoteWPF
- 反馈：https://github.com/Hxv1999/DailyNoteWPF/issues
