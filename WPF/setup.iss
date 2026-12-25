#define MyAppName "每日速记"
#define MyAppVersion "1.0.11"
#define MyAppPublisher "少年如故"
#define MyAppURL "https://github.com/Hxv1999/DailyNoteWPF"
#define MyAppExeName "每日速记.exe"
#define MyAppId "{{8F3B7A21-5C4E-4D9A-B6F2-1E7C0A9D5B34}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
; 安装包显示版本为 1.0.11；文件属性里的数值版本仍用四段数字 1.0.11.0
VersionInfoVersion=1.0.11.0
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
; 默认安装到用户目录（Program Files 普通用户无写权限）；重装时优先用上次安装位置
DefaultDirName={code:GetDefaultDir}
DefaultGroupName={#MyAppName}
UsePreviousAppDir=yes
AllowNoIcons=yes
OutputDir=..\installer
OutputBaseFilename=每日速记_1.0.11_安装包
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}

[Languages]
; 安装向导、卸载程序全部使用简体中文；单一语言时不再弹出语言选择页
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务:"; Flags: unchecked
Name: "quicklaunch"; Description: "创建「开始」菜单快捷方式"; GroupDescription: "附加任务:"

[Files]
Source: "publish_v104\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "ui.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: quicklaunch
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
Name: "{group}\使用说明"; Filename: "{app}\使用说明.txt"; Tasks: quicklaunch

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\*.txt"
Type: files; Name: "{app}\*.json"

[Code]
{ 重装/升级时读取上次安装位置作为默认目录；未安装过则回退到 LOCALAPPDATA }
function GetDefaultDir(Param: String): String;
var
  S: String;
begin
  Result := ExpandConstant('{localappdata}\{#MyAppName}');
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1', 'InstallLocation', S) then
  begin
    if (S <> '') and DirExists(S) then
      Result := S;
  end;
end;
