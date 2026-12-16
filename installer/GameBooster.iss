; Game Booster installer (Inno Setup). Built by .github/workflows/release.yml:
;   iscc /DAppVersion=X.Y.Z /DSourceExe=out\GameBooster.exe installer\GameBooster.iss
; Installs for the current user only (no admin prompt), like the in-app updater expects:
; the exe lives in a folder the user can write, so Update can swap it in place.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\out\GameBooster.exe"
#endif

[Setup]
AppId={{A79566DF-84B2-4BDA-992E-E0CA39F7EEB4}
AppName=Game Booster
AppVersion={#AppVersion}
AppVerName=Game Booster {#AppVersion}
AppPublisher=Game Booster
AppPublisherURL=https://github.com/sensengutierrez/game-booster
AppSupportURL=https://github.com/sensengutierrez/game-booster/issues
AppUpdatesURL=https://github.com/sensengutierrez/game-booster/releases
DefaultDirName={autopf}\Game Booster
DefaultGroupName=Game Booster
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..
OutputBaseFilename=GameBooster-Setup-v{#AppVersion}
SetupIconFile=..\src\GameBooster\Assets\icon.ico
UninstallDisplayIcon={app}\GameBooster.exe
UninstallDisplayName=Game Booster
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Close a running Game Booster first (it restores frozen apps when it closes).
AppMutex=GameBooster.SingleInstance
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "GameBooster.exe"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Game Booster"; Filename: "{app}\GameBooster.exe"; Comment: "Boost your PC for games"
Name: "{autodesktop}\Game Booster"; Filename: "{app}\GameBooster.exe"; Comment: "Boost your PC for games"; Tasks: desktopicon

[Run]
Filename: "{app}\GameBooster.exe"; Description: "Open Game Booster now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Turn off "Start with Windows". Settings in %LocalAppData%\GameBooster are kept.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v GameBooster /f"; Flags: runhidden; RunOnceId: "RemoveStartup"

[UninstallDelete]
Type: files; Name: "{app}\GameBooster.exe.old"
