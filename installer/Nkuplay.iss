; Nkuplay 的安装包，用 Inno Setup 7 编（7 才自带简体中文）。平时由 scripts\package.ps1 调用：
;   ISCC /DAppVersion=0.1.0 /DSourceDir=<发布好的文件夹> /O<输出文件夹> installer\Nkuplay.iss
; 装到当前用户自己的目录（%LOCALAPPDATA%\Programs\Nkuplay），不用管理员权限。
; 这个文件要存成带 BOM 的 UTF-8，不然中文会乱码。

#ifndef AppVersion
  #error 用 /DAppVersion=x.y.z 传版本号
#endif
#ifndef SourceDir
  #define SourceDir "..\target\package\Nkuplay"
#endif

[Setup]
; AppId 决定升级、卸载认的是哪个程序，发过以后不能改。
AppId={{1E03F3D2-996C-4E8B-95B6-5253A8F65EEC}
AppName=Nkuplay
AppVersion={#AppVersion}
AppVerName=Nkuplay {#AppVersion}
AppPublisher=SubaRudesu7
AppPublisherURL=https://github.com/SubaRudesu7/Nkuplay
AppSupportURL=https://github.com/SubaRudesu7/Nkuplay/issues
AppUpdatesURL=https://github.com/SubaRudesu7/Nkuplay/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\Nkuplay
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 和界面工程的 TargetPlatformMinVersion 一样：Windows 10 2004 起。
MinVersion=10.0.19041
; 跟随系统深浅色。
WizardStyle=modern dynamic
CloseApplications=yes
UninstallDisplayIcon={app}\Nkuplay.exe
UninstallDisplayName=Nkuplay
; 文件名带平台，和压缩包一致；以后有别的平台也照这个写。
OutputBaseFilename=Nkuplay-{#AppVersion}-win-x64-setup
Compression=lzma2/ultra64
SolidCompression=yes

[Languages]
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Nkuplay"; Filename: "{app}\Nkuplay.exe"
Name: "{autodesktop}\Nkuplay"; Filename: "{app}\Nkuplay.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Nkuplay.exe"; Description: "{cm:LaunchProgram,Nkuplay}"; Flags: nowait postinstall skipifsilent
