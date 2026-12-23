; LinkSteer Inno Setup Installer
; Build after running installer\publish.ps1

#define MyAppName "LinkSteer"
#define MyAppVersion "0.4.0"
#define MyAppPublisher "LinkSteer"
#define MyAppExeName "LinkSteer.exe"
#define ServiceName "LinkSteerService"

[Setup]
AppId={{8D6E4A21-5B9B-4F6D-9B3B-1A8B7E42B901}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\third_party\WinDivert-2.2.2-A\LICENSE
OutputDir=..\dist
OutputBaseFilename=LinkSteer-Setup-{#MyAppVersion}
SetupIconFile=..\assets\branding\linksteer.ico
UninstallDisplayIcon={app}\App\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\Service\*"; DestDir: "{app}\Service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\publish\App\*"; DestDir: "{app}\App"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\App\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\App\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden; StatusMsg: "Stopping existing service..."
Filename: "sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden
Filename: "sc.exe"; Parameters: "create {#ServiceName} binPath= ""{app}\Service\LinkSteer.Service.exe"" start= auto DisplayName= ""LinkSteer Routing Service"""; Flags: runhidden; StatusMsg: "Registering LinkSteer service..."
Filename: "sc.exe"; Parameters: "description {#ServiceName} ""Per-application network routing service for LinkSteer."""; Flags: runhidden
Filename: "sc.exe"; Parameters: "start {#ServiceName}"; Flags: runhidden; StatusMsg: "Starting LinkSteer service..."
Filename: "{app}\App\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/IM {#MyAppExeName} /F"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden; RunOnceId: "StopSvc"
Filename: "sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden; RunOnceId: "DelSvc"
Filename: "sc.exe"; Parameters: "stop WinDivert"; Flags: runhidden; RunOnceId: "StopWinDivert"
Filename: "sc.exe"; Parameters: "delete WinDivert"; Flags: runhidden; RunOnceId: "DelWinDivert"
Filename: "reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v LinkSteer /f"; Flags: runhidden; RunOnceId: "DelRunLinkSteer"
Filename: "reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v AppLanes /f"; Flags: runhidden; RunOnceId: "DelRunAppLanes"
Filename: "reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v NetLanes /f"; Flags: runhidden; RunOnceId: "DelRunNetLanes"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\LinkSteer"

[Code]
const
  DotNet10RuntimeUrl = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe';
  DotNet10InstallerFile = 'windowsdesktop-runtime-win-x64.exe';

var
  DownloadPage: TDownloadWizardPage;
  NeedDotNetInstall: Boolean;

function IsDotNet10DesktopInstalled: Boolean;
var
  FindRec: TFindRec;
  DotNetRoot: String;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    try
      Result := True;
    finally
      FindClose(FindRec);
    end;
    Exit;
  end;

  DotNetRoot := GetEnv('DOTNET_ROOT');
  if DotNetRoot <> '' then
  begin
    if FindFirst(AddBackslash(DotNetRoot) + 'shared\Microsoft.WindowsDesktop.App\10.*', FindRec) then
    begin
      try
        Result := True;
      finally
        FindClose(FindRec);
      end;
    end;
  end;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Choice: Integer;
begin
  Result := True;
  if CurPageID = wpReady then
  begin
    NeedDotNetInstall := False;
    if not IsDotNet10DesktopInstalled then
    begin
      if WizardSilent then
        Choice := IDYES
      else
        Choice := SuppressibleMsgBox(
          'LinkSteer requires the Microsoft .NET 10.0 Desktop Runtime (x64), which was not detected on this PC.' + #13#10#13#10 +
          'Click Yes to automatically download and install it now (~60 MB), No to continue without installing it, or Cancel to abort setup.',
          mbConfirmation, MB_YESNOCANCEL, IDYES);

      if Choice = IDCANCEL then
      begin
        Result := False;
        Exit;
      end;

      if Choice = IDYES then
      begin
        DownloadPage.Clear;
        DownloadPage.Add(DotNet10RuntimeUrl, DotNet10InstallerFile, '');
        DownloadPage.Show;
        try
          try
            DownloadPage.Download;
            NeedDotNetInstall := True;
            Result := True;
          except
            if DownloadPage.AbortedByUser then
              Log('Aborted by user.')
            else
              SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
            Result := False;
          end;
        finally
          DownloadPage.Hide;
        end;
      end;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Args: String;
begin
  if CurStep = ssInstall then
  begin
    Exec('taskkill.exe', '/IM LinkSteer.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('taskkill.exe', '/IM AppLanes.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('taskkill.exe', '/IM NetLanes.App.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'stop {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'stop AppLanesService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'delete AppLanesService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'stop NetLanesService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'delete NetLanesService', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1000);
    Exec('sc.exe', 'stop WinDivert', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec('sc.exe', 'delete WinDivert', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(500);

    if NeedDotNetInstall and FileExists(ExpandConstant('{tmp}\' + DotNet10InstallerFile)) then
    begin
      WizardForm.StatusLabel.Caption := 'Installing Microsoft .NET 10.0 Desktop Runtime...';
      if WizardSilent then
        Args := '/install /quiet /norestart'
      else
        Args := '/install /passive /norestart';
      Exec(ExpandConstant('{tmp}\' + DotNet10InstallerFile), Args, '', SW_SHOW, ewWaitUntilTerminated, ResultCode);
      if (ResultCode <> 0) and (ResultCode <> 1638) and (ResultCode <> 3010) then
      begin
        SuppressibleMsgBox(
          'Microsoft .NET 10.0 Desktop Runtime installer exited with code ' + IntToStr(ResultCode) +
          '. You may need to install .NET 10 Desktop Runtime manually before LinkSteer can start.',
          mbError, MB_OK, IDOK);
      end;
    end;
  end;
end;
