; Game Booster installer (Inno Setup). Built by .github/workflows/release.yml:
;   iscc /DAppVersion=X.Y.Z /DSourceExe=out\GameBooster.exe installer\GameBooster.iss
; Installs like a normal Windows app: C:\Program Files\Game Booster, for all users (admin prompt),
; Start menu + Desktop shortcut, listed in Settings > Apps with icon, publisher and version.
; The in-app Update button downloads the newest Setup and runs it silently.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\out\GameBooster.exe"
#endif
#define AppGuid "{A79566DF-84B2-4BDA-992E-E0CA39F7EEB4}"

[Setup]
AppId={{A79566DF-84B2-4BDA-992E-E0CA39F7EEB4}
AppName=Game Booster
AppVersion={#AppVersion}
AppVerName=Game Booster {#AppVersion}
AppPublisher=Game Booster
AppPublisherURL=https://github.com/sensengutierrez/game-booster
AppSupportURL=https://github.com/sensengutierrez/game-booster/issues
AppUpdatesURL=https://github.com/sensengutierrez/game-booster/releases
AppComments=Boosts old PCs for games: frees RAM, pauses background apps, restores everything after.
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Game Booster
VersionInfoDescription=Game Booster Setup
VersionInfoCompany=Game Booster
DefaultDirName={autopf}\Game Booster
DefaultGroupName=Game Booster
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..
OutputBaseFilename=GameBooster-Setup-v{#AppVersion}
SetupIconFile=..\src\GameBooster\Assets\icon.ico
WizardImageFile=wizard.bmp,wizard@2x.bmp
WizardSmallImageFile=wizard-small.bmp,wizard-small@2x.bmp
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
; Normal install: a checkbox on the last page. Silent install (in-app Update): reopen the app by itself.
Filename: "{app}\GameBooster.exe"; Description: "Open Game Booster now"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\GameBooster.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
; Turn off "Start with Windows". Settings in %LocalAppData%\GameBooster are kept.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v GameBooster /f"; Flags: runhidden; RunOnceId: "RemoveStartup"

[UninstallDelete]
Type: files; Name: "{app}\GameBooster.exe.old"

[Code]
const
  UserUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppGuid}_is1';

// The in-app Update closes Game Booster and starts Setup at the same moment: give it time to exit.
function InitializeSetup(): Boolean;
var
  i: Integer;
begin
  i := 0;
  while CheckForMutexes('GameBooster.SingleInstance') and (i < 30) do
  begin
    Sleep(500);
    i := i + 1;
  end;
  Result := True;
end;

// v0.10.1 installed per user (in AppData). Remove that copy so there is only one Game Booster.
procedure RemoveUserInstall();
var
  Uninst: String;
  Code: Integer;
begin
  if RegQueryStringValue(HKCU, UserUninstallKey, 'UninstallString', Uninst) then
  begin
    Uninst := RemoveQuotes(Uninst);
    if FileExists(Uninst) then
      Exec(Uninst, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then RemoveUserInstall();
end;
