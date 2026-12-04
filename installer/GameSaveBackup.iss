#define MyAppName "游戏存档自动备份"
#ifndef MyAppVersion
  #define MyAppVersion "1.0"
#endif
#define MyAppPublisher "TRSEIMC"
#define MyAppURL "https://github.com/TCBOMC/GameSaveBackup"
#define MyAppExeName "GameSaveBackup.exe"
#define MyAppId "{{8d67ed57-3f23-408a-a8ec-0188725566b7}}"
#define SourceDir "..\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\GameSaveBackup
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=GameSaveBackup_Setup_{#MyAppVersion}
SetupIconFile={#SourceDir}\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
; dialog 让用户在安装时选择 仅我/所有用户，commandline 支持 /ALLUSERS 与 /CURRENTUSER 覆盖
PrivilegesRequiredOverridesAllowed=commandline dialog
; 默认 yes 会沿用上次安装模式并跳过选择框；设为 no 保证每次都先询问 仅我/所有用户
UsePreviousPrivileges=no
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
; auto：匹配到系统 UI 语言就直接显示该语言，匹配不到才弹选择框（默认 uilanguage，微软推荐）
ShowLanguageDialog=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "simpchinese"; MessagesFile: "Languages\ChineseSimplified.isl"
Name: "tradchinese"; MessagesFile: "Languages\ChineseTraditional.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,lang\it_IT.ts"

[Run]
; postinstall 在完成页生成复选框，默认勾选；runasoriginaluser 以启动安装器的用户权限运行（非提权），skipifsilent 避免静默安装时自动启动
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app.ico"
Name: "{autoprograms}\{#MyAppName}\Uninstall"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\app.ico"; Tasks: desktopicon

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'GameSaveBackup');
end;
