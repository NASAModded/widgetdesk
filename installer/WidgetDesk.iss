; WidgetDesk installer (Inno Setup 6+)
; Per-user install into %LOCALAPPDATA%\Programs\WidgetDesk, no admin prompt.
; Build with installer\build-installer.ps1, which passes AppVersion, PublishDir
; and OutputDir on the ISCC command line.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "WidgetDesk"
#define AppPublisher "NASAModded"
#define AppURL "https://github.com/NASAModded/widgetdesk"
#define AppExeName "WidgetDesk.exe"

[Setup]
; Stable AppId: lets new installers upgrade the same installation and uninstaller.
AppId={{F0430CF0-C5FB-41F9-96BD-568C7AE88BA8}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases/latest
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}

DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

OutputDir={#OutputDir}
OutputBaseFilename=WidgetDesk-Setup-{#AppVersion}
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\Assets\app.ico
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
AllowNoIcons=yes
SetupLogging=yes

; Silent updates are started by WidgetDesk itself: Setup force-closes the old
; process through Restart Manager, installs, and [Run] starts the new version.
CloseApplications=force
RestartApplications=no
RestartIfNeededByRun=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}/*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\app.ico"; Comment: "Desktop widgets: clock, weather, music"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\app.ico"; Tasks: desktopicon

[Registry]
; Remove the app's HKCU Run autostart entry on uninstall without touching it on install.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "WidgetDesk"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExeName}"; Flags: nowait; Check: WizardSilent

[UninstallRun]
; Inno's uninstaller does not use Restart Manager, so stop WidgetDesk first;
; otherwise its DLLs stay locked and the uninstaller leaves them behind.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExeName}"; Flags: runhidden; RunOnceId: "StopWidgetDesk"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\WidgetDesk\updates"
