; Installs KeepTomorrow for all users: the service, which filters and holds the lock, and the app.
; Build it with build.ps1, which publishes both into bin\publish first. Needs Inno Setup 6.

#define AppName "KeepTomorrow"
#define AppUrl "https://keeptomorrow.app"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{2B74B892-34B5-41DB-99FB-BB2C3AA5BB99}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
DefaultDirName={autopf}\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
; Installing and uninstalling need admin rights, which a locked user doesn't have.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; The app holds this mutex while it's open, so setup and uninstall can ask to close it.
AppMutex=KeepTomorrowApp
UninstallDisplayIcon={app}\KeepTomorrow.exe
OutputDir=bin
OutputBaseFilename=KeepTomorrow-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "bin\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\KeepTomorrow.exe"

[Run]
Filename: "{app}\KeepTomorrow.Service.exe"; Parameters: "install"; StatusMsg: "Starting the filter..."; Flags: runhidden
; As the person who started setup, not the admin: the lock applies to whoever locks from the app.
Filename: "{app}\KeepTomorrow.exe"; Description: "Open KeepTomorrow"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
; Also lifts the lock and removes every setting the service made.
Filename: "{app}\KeepTomorrow.Service.exe"; Parameters: "uninstall"; Flags: runhidden; RunOnceId: "RemoveService"

[Code]
var
  Stopped, Installed: Boolean;

function Lists(Suffix: String): String;
begin
  Result := ExpandConstant('{app}\lists') + Suffix;
end;

// An update replaces the service's files, so it has to stop first. "install" starts it again.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Stopped := Exec(ExpandConstant('{sys}\net.exe'), 'stop {#AppName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
  Result := '';
end;

// The old lists move aside, so lists an update no longer ships don't stay blocked. They go once the new ones are in.
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    RenameFile(Lists(''), Lists('.old'))
  else if CurStep = ssPostInstall then
  begin
    DelTree(Lists('.old'), True, True, True);
    Installed := True;
  end;
end;

// A failed or cancelled update puts the old lists back and starts the service again. Otherwise
// the PC would have no DNS at all, because Windows stays pointed at the stopped filter.
procedure DeinitializeSetup();
var
  ResultCode: Integer;
begin
  if Installed or not Stopped then
    Exit;
  if DirExists(Lists('.old')) then
  begin
    DelTree(Lists(''), True, True, True);
    RenameFile(Lists('.old'), Lists(''));
  end;
  Exec(ExpandConstant('{sys}\sc.exe'), 'start {#AppName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
