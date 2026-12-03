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
; One setup at a time, for all users and SYSTEM: the old version runs on during an update and may start one too.
SetupMutex=Global\KeepTomorrowSetup
UninstallDisplayIcon={app}\KeepTomorrow.exe
; A failed update keeps the old version's entry in Apps, since the old version comes back.
CreateUninstallRegKey=not UpdateFailed
OutputDir=bin
OutputBaseFilename=KeepTomorrow-{#AppVersion}-setup
#ifdef SignRelease
SignTool=kt
SignedUninstaller=yes
#endif
#ifdef Debug
; scripts\publish-windows.ps1 reads this, so a debug build never goes out as an update.
VersionInfoProductTextVersion={#AppVersion} debug
#endif
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\App\KeepTomorrow.ico
WizardSmallImageFile=wizard-55.png,wizard-110.png

[Files]
Source: "bin\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Last, so the service starts once every file is in.
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: StartNew

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\KeepTomorrow.exe"

[Run]
; As the person who started setup, not the admin: the lock applies to whoever locks from the app.
Filename: "{app}\KeepTomorrow.exe"; Description: "Open KeepTomorrow"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
; Also lifts the lock and removes every setting the service made.
Filename: "{app}\KeepTomorrow.Service.exe"; Parameters: "uninstall"; WorkingDir: "{sys}"; Flags: runhidden; RunOnceId: "RemoveService"

[UninstallDelete]
; Left by an update that was cut off (see PrepareToInstall).
Type: filesandordirs; Name: "{app}.old"

[Code]
var
  Updating, Failed: Boolean;

function App(Suffix: String): String;
begin
  Result := ExpandConstant('{app}') + Suffix;
end;

function Run(Filename, Parameters: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(Filename, Parameters, ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

procedure StopService;
begin
  Run(ExpandConstant('{sys}\net.exe'), 'stop {#AppName}');
end;

function RunningFrom(Filename: String): Boolean;
var
  Locator, Wmi, Service, Process: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Locator.ConnectServer('.', 'root\cimv2');
    Wmi.Security_.Privileges.AddAsString('SeDebugPrivilege', True);
    Service := Wmi.Get('Win32_Service.Name="{#AppName}"');
    if Service.State <> 'Running' then
      Exit;
    Process := Wmi.Get(Format('Win32_Process.Handle="%d"', [Integer(Service.ProcessId)]));
    Result := CompareText(Process.ExecutablePath, Filename) = 0;
  except
    Log('Could not verify the running service: ' + GetExceptionMessage);
  end;
end;

// SCM can restart the previous process while "install" is changing its configured path.
function StartService(Folder: String): Boolean;
var
  Filename: String;
begin
  Filename := App(Folder) + '\KeepTomorrow.Service.exe';
  Result := Run(Filename, 'install');
  if Result and not RunningFrom(Filename) then
  begin
    Log('Restarting the service to switch to ' + Filename);
    StopService;
    Result := Run(Filename, 'install') and RunningFrom(Filename);
  end;
end;

function PathIsDirectoryEmpty(Path: String): Integer;
  external 'PathIsDirectoryEmptyW@shlwapi.dll stdcall';

// Windows can count deleted files until their handles close. Free the install name for reuse.
procedure RemoveEmptyFolder(Path: String);
var
  Temp: String;
begin
  if (PathIsDirectoryEmpty(Path) = 0) or RemoveDir(Path) then
    Exit;
  Temp := GenerateUniqueName(ExtractFileDir(Path), '.tmp');
  if not RenameFile(Path, Temp) then
  begin
    Log('Could not remove the empty folder: ' + Path);
    Exit;
  end;
  if RemoveDir(Temp) then
    Exit;
  try
    RestartReplace(Temp, '');
    Log('Removing the empty folder at the next boot: ' + Temp);
  except
    Log('Could not schedule removal of ' + Temp + ': ' + GetExceptionMessage);
  end;
end;

function ServiceUsesOldFolder: Boolean;
var
  Service: String;
begin
  Result := RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\{#AppName}', 'ImagePath', Service) and
    (Pos(Lowercase(App('.old\')), Lowercase(Service)) > 0);
end;

procedure DeleteOld;
var
  Old: String;
  Attempt: Integer;
begin
  Old := App('.old');
  for Attempt := 1 to 10 do
  begin
    if not DirExists(Old) or DelTree(Old, True, True, True) then
      Exit;
    RemoveEmptyFolder(Old);
    if not DirExists(Old) then
      Exit;
    Sleep(1000);
  end;
  Log('Could not remove ' + Old);
end;

// An update moves the old version aside as a whole and runs it from there until the new one answers, so the PC
// keeps its filter even if the update is cut off. A failed or cancelled update puts it back: Inno's own rollback
// deletes new files but doesn't restore replaced ones. Files an update no longer ships, like a list, go with the
// old version.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  // The last update was cut off, and the old version still runs from KeepTomorrow.old. It stays there for now.
  if ServiceUsesOldFolder then
  begin
    DelTree(App(''), True, True, True);
    Updating := True;
    Exit;
  end;
  if not DirExists(App('')) then
    Exit;
  DeleteOld;
  StopService;
  Updating := RenameFile(App(''), App('.old'));
  if Updating then
    StartService('.old')
  else
  begin
    StartService('');
    Result := 'Some of KeepTomorrow''s files are in use. Please restart the PC and try again.';
  end;
end;

// If the new version doesn't answer, setup still runs to the end (an error here wouldn't stop it) and sorts it
// out then.
procedure StartNew;
begin
  if Updating then
    StopService;
  Failed := not StartService('');
  if not Failed then
    Exit;
  if Updating then
  begin
    StopService;
    StartService('.old');
  end
  else
    Run(App('\KeepTomorrow.Service.exe'), 'uninstall'); // Leaves no settings behind, so names resolve again.
end;

function UpdateFailed: Boolean;
begin
  Result := Updating and Failed;
end;

// Copy into the existing directory while the old service keeps filtering.
procedure RestoreOld;
var
  Code: Integer;
begin
  if not Updating then
    Exit;
  Updating := False;
  if not ServiceUsesOldFolder then
  begin
    StopService;
    StartService('.old');
  end;
  if Exec(ExpandConstant('{sys}\robocopy.exe'), '"' + App('.old') + '" "' + App('') +
    '" /E /PURGE /IS /IT /IM /XJ /R:2 /W:1', ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, Code) and
    (Code < 8) then
  begin
    StopService;
    if StartService('') then
    begin
      DeleteOld;
      Exit;
    end;
    StopService;
  end
  else
    Log(Format('Could not restore the old files (robocopy %d).', [Code]));
  StartService('.old');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then
    Exit;
  // A plain MsgBox would wait forever in a silent update, which runs where nobody sees it.
  if UpdateFailed then
  begin
    RestoreOld;
    SuppressibleMsgBox('KeepTomorrow''s new version didn''t start, so the old one runs again.', mbError, MB_OK, IDOK);
  end
  else
  begin
    Updating := False;
    DeleteOld;
    if Failed then
      SuppressibleMsgBox('KeepTomorrow''s service didn''t start. Please restart the PC and run setup again.', mbError, MB_OK, IDOK);
  end;
end;

// For an update that was cancelled or failed while copying, which Inno rolled back.
procedure DeinitializeSetup();
begin
  RestoreOld;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usPostUninstall then
  begin
    RemoveEmptyFolder(App('.old'));
    RemoveEmptyFolder(App(''));
  end;
end;
