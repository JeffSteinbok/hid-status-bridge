; Per-user, no-administrator installer for HidStatusBridge (Inno Setup 6).
; Build with: iscc /DAppVersion=x.y.z /DZipPath=<hidstatus-win-x64.zip> /DOutDir=<dir> installer\HidStatusBridge.iss
; The ZIP is the release archive. It is staged with Manage-HidStatusBridge.ps1 (checksum, catalog check,
; versions\<ver>, current junction, scheduled task), so the installer and the manual steps agree.
#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif
#ifndef ZipPath
  #error Pass /DZipPath=<path to hidstatus-win-x64.zip>
#endif
#ifndef ZipSha256
  #define ZipSha256 GetSHA256OfFile(ZipPath)
#endif
#ifndef OutDir
  #define OutDir "..\artifacts"
#endif

[Setup]
AppId={{6F1B7C3E-2D54-4A9B-9C0E-7A5D3B1E8F42}
AppName=HidStatusBridge
AppVersion={#AppVersion}
AppPublisher=Jeff Steinbok
AppPublisherURL=https://github.com/JeffSteinbok/hid-status-bridge
DefaultDirName={localappdata}\HidStatusBridge
UsePreviousAppDir=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DisableProgramGroupPage=yes
DisableReadyPage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutDir}
OutputBaseFilename=HidStatusBridge-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=HidStatusBridge
UninstallFilesDir={app}\tools
MinVersion=10.0
; Setup would otherwise pass RedirectionGuard to the PowerShell it starts, which then cannot traverse the
; unprivileged `current` junction this layout is built on. The installer never runs elevated.
RedirectionGuard=no

[Files]
Source: "{#ZipPath}"; DestName: "hidstatus-win-x64.zip"; Flags: dontcopy
Source: "Install-HidStatusBridge.ps1"; Flags: dontcopy
Source: "Install-HidStatusBridge.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion

[Tasks]
Name: startnow; Description: "Start the bridge now (shares no devices until you select them)"

[UninstallDelete]
; The helper removes the current and .previous-* junctions first, so these hold only real folders.
Type: filesandordirs; Name: "{app}\versions"
Type: files; Name: "{app}\tools\install.json"
Type: files; Name: "{app}\tools\*.log"

[Code]
var
  PwshPath: String;

function Quote(const S: String): String;
begin
  Result := '"' + S + '"';
end;

function ParamValue(const Name: String; const Default: String): String;
var
  I: Integer;
  Prefix, Arg: String;
begin
  Result := Default;
  Prefix := '/' + Uppercase(Name) + '=';
  for I := 1 to ParamCount do
  begin
    Arg := ParamStr(I);
    if Pos(Prefix, Uppercase(Arg)) = 1 then
      Result := Copy(Arg, Length(Prefix) + 1, MaxInt);
  end;
end;

function HasSwitch(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/' + Name) = 0 then Result := True;
end;

function FindPwsh(): Boolean;
var
  Code: Integer;
begin
  { Needs PowerShell 7.2 or newer, which Manage-HidStatusBridge.ps1 already requires. }
  PwshPath := 'pwsh.exe';
  Result := Exec(PwshPath, '-NoProfile -NonInteractive -Command "exit ($PSVersionTable.PSVersion -ge [version]''7.2'' ? 0 : 3)"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function InitializeSetup(): Boolean;
begin
  Result := FindPwsh();
  if not Result then
    SuppressibleMsgBox('HidStatusBridge needs PowerShell 7.2 or newer.' + #13#10 + #13#10 +
      'Install it with: winget install Microsoft.PowerShell' + #13#10 + 'Then run this setup again.',
      mbCriticalError, MB_OK, IDOK);
end;

function RunScript(const Script, Args, LogName: String): Integer;
var
  Log: String;
begin
  Log := ExpandConstant('{app}\tools\' + LogName);
  ForceDirectories(ExpandConstant('{app}\tools'));
  { Always capture output to a log so a failure can be diagnosed on a silent install. }
  Exec('cmd.exe', '/C ""' + PwshPath + '" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ' +
    Quote(Script) + ' ' + Args + ' > ' + Quote(Log) + ' 2>&1"',
    '', SW_HIDE, ewWaitUntilTerminated, Result);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Args: String;
  Code: Integer;
begin
  { Stage, switch and register before files are copied so a failure aborts Setup with a non-zero exit code. }
  ExtractTemporaryFile('hidstatus-win-x64.zip');
  ExtractTemporaryFile('Install-HidStatusBridge.ps1');
  Args := '-Root ' + Quote(ExpandConstant('{app}')) +
    ' -Zip ' + Quote(ExpandConstant('{tmp}\hidstatus-win-x64.zip')) +
    ' -Sha256 {#ZipSha256} -Version {#AppVersion}' +
    ' -Port ' + ParamValue('PORT', '8765');
  if ParamValue('TASKNAME', '') <> '' then Args := Args + ' -TaskName ' + Quote(ParamValue('TASKNAME', ''));
  if WizardIsTaskSelected('startnow') then Args := Args + ' -Start';
  Code := RunScript(ExpandConstant('{tmp}\Install-HidStatusBridge.ps1'), Args, 'install.log');
  if Code <> 0 then
    Result := 'Setup could not finish (exit code ' + IntToStr(Code) + '). The previous version, settings and task were left in place. See ' +
      ExpandConstant('{app}\tools\install.log')
  else
    Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  Result := FindPwsh();
  if not Result then
    SuppressibleMsgBox('PowerShell 7.2 or newer is needed to remove the scheduled task. Install it with: winget install Microsoft.PowerShell',
      mbCriticalError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Args: String;
  Code: Integer;
  Purge: Boolean;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Purge := HasSwitch('PURGEDATA');
  if (not Purge) and (not UninstallSilent) then
    Purge := SuppressibleMsgBox('Also delete your settings and device identity?' + #13#10 +
      'Choose No to keep them for a later reinstall.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  Args := '-Uninstall -Root ' + Quote(ExpandConstant('{app}'));
  if Purge then Args := Args + ' -PurgeData';
  if ParamValue('TASKNAME', '') <> '' then Args := Args + ' -TaskName ' + Quote(ParamValue('TASKNAME', ''));
  Code := RunScript(ExpandConstant('{app}\tools\Install-HidStatusBridge.ps1'), Args, 'uninstall.log');
  { Stop here so program files are not deleted while the task still points at them. }
  if Code <> 0 then
    RaiseException('The scheduled task or running bridge could not be removed (exit code ' + IntToStr(Code) +
      '). Nothing was deleted. See ' + ExpandConstant('{app}\tools\uninstall.log'));
end;
