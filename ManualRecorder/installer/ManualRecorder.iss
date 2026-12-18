#define AppName "Manual Recorder"
#define AppVersion "0.1.0"
#define AppExeName "ManualRecorder.exe"

[Setup]
AppId={{4BEA6B21-5B0E-4F74-A6A5-3B3AFD6E5A2A}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher="Manual Recorder"
DefaultDirName={localappdata}\Programs\Manual Recorder
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
OutputDir=..\dist
OutputBaseFilename=ManualRecorder_Setup
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
WizardStyle=modern
DisableProgramGroupPage=yes
Uninstallable=yes

[Files]
Source: "..\publish\ManualRecorder.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "デスクトップショートカットを作成"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{#AppName}を起動"; Flags: postinstall nowait skipifsilent
