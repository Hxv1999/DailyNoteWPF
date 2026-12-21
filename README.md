# 每日速记

一款 Windows 桌面便签工具，像笔记本一样每天自动打开当天的文本文件，支持 Word 式自动编号、原生亚克力透明外观与深色模式。

![版本](https://img.shields.io/badge/version-v1.0.2-blue) ![平台](https://img.shields.io/badge/platform-Windows%2011-brightgreen) ![技术](https://img.shields.io/badge/built%20with-WPF%20%2B%20.NET%2010-purple)

## 功能特性

- **每日一记**：每天自动打开 `yyyy-MM-dd.txt`，编辑自动保存，下次打开回到上次光标位置。
- **日期回看**：点标题栏的日期按钮打开月历，仅有记录的日期高亮可点，支持翻月；点选即切换，随时「回到今日」。
- **Word 式自动编号**：输入 `1.` 回车生成下一个编号，删除后自动递减保持连续；多套规则同时启用、各自独立计数。
- **丰富的编号格式**：支持 `{n}` 数字、`{A}/{a}` 字母、`{C}` 中文数字、`{O}` 圈号及 `{n}.{n}` 多级编号，模板可自定义前后缀。规则可单独启用/停用。
- **编号续写与重开**：普通文字行不打断计数，跨段落可继续延续同一编号序列；隔了空行或文字后手写起始编号（如 `1.`）则另起一段重新从 1 开始。
- **空编号取消**：自动生成的编号未输入内容时再次回车，编号自动去掉并变空行（Word 式退出列表）。
- **双外观 + 三种配色**：类纸效果（8 种纸色）/ Win11 原生亚克力透明，均支持浅色、深色、跟随系统。
- **透明度 0%~100%**：整个界面（含卡片、导航栏）随透明度联动，实时预览所见即所得。
- **最小化到系统托盘**：可开关，开启后最小化到右下角托盘，双击恢复。
- **禁止多开**：重复启动只激活已有窗口。
- **其他**：纯文本复制、置顶、清空确认、自定义数据目录、程序内检查更新与下载。

## 下载与安装

从 [Releases](https://github.com/Hxv1999/DailyNoteWPF/releases) 下载最新安装包 `DailyNoteWPF-<版本>-setup.exe`，双击安装即可。

- 安装包**内置 .NET 运行时**，无需单独安装 .NET。
- 默认安装到 `%LOCALAPPDATA%\每日速记`，保证笔记与配置可写；安装过程可选创建桌面和开始菜单快捷方式。
- 卸载：控制面板 → 程序和功能 → 每日速记。

也可下载 Release 中的绿色版 exe 直接运行（无需安装）。

## 快速上手

1. 打开程序，在空白页输入 `1.` 后按回车，开始编号。
2. 继续输入内容并回车，自动延续编号；在条目中间回车会插入编号并顺延后续。
3. 删除某条编号行，后续编号自动递减。
4. 混用 `1.`、`A.`、`①` 等不同格式，各规则独立计数；举例：手写 `1.XXXX` 回车后隔几行说明文字，再写 `2.` 回车会自动延续为 `3.`（续写）。若想另起一段重新编号，空一行后手写 `1.`，它不会再被改成 `3.`，回车顺延为 `2.`、`3.`。
5. Shift+回车为普通换行（不新增编号）。
6. 点标题栏日期（如 `12-19 ▾`）打开月历，点高亮日期切换、用 ‹ / › 翻月；「回到今日」随时返回当天。
7. 编辑区按 ↑ / ↓ 按逻辑行跳到上一行 / 下一行（自动换行的长行算一条）。
7. 点标题栏 `v1.0.2` 进入设置 → 外观，调整外观、配色、透明度与托盘行为；设置 → 编号维护规则。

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
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -o publish_v102

# 制作安装包（需安装 Inno Setup 6，编译 setup.iss）
ISCC.exe setup.iss
```

## 数据文件

程序目录下按天生成 `yyyy-MM-dd.txt`；`.caret.json` 记录光标位置；`settings.json` 保存全部配置（外观、透明度、规则启用状态等）。可在设置的「存储」页自定义数据文件夹。

## 项目结构

| 文件 | 说明 |
|------|------|
| `MainWindow.xaml / .cs` | 主窗口、每日文件、自动保存、托盘 |
| `SettingsWindow.xaml / .cs` | 分类设置界面（外观/存储/编号/关于） |
| `AutoNumber.cs` | Word 式多规则编号引擎 |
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
