; WinClean Inno Setup Script
; Build via: ISCC.exe installer\WinClean.iss
; Or with overrides: ISCC.exe /DMyAppVersion=1.0.13 /DMyArch=x64 /DMySourceExe=..\src\frm_cleanup\publish-x64\WinClean.exe installer\WinClean.iss

#ifndef MyAppName
  #define MyAppName "WinClean"
#endif

#ifndef MyAppVersion
  #define MyAppVersion "1.0.13"
#endif

#ifndef MyAppPublisher
  #define MyAppPublisher "ThanhNguyenVN93"
#endif

#ifndef MyAppURL
  #define MyAppURL "https://github.com/ThanhNguyenVN93/WinClean"
#endif

#ifndef MyAppExeName
  #define MyAppExeName "WinClean.exe"
#endif

#ifndef MyArch
  #define MyArch "x64"
#endif

#ifndef MySourceExe
  #if MyArch == "x86"
    #define MySourceExe "..\src\frm_cleanup\publish-x86\WinClean.exe"
  #else
    #define MySourceExe "..\src\frm_cleanup\publish-x64\WinClean.exe"
  #endif
#endif

#ifndef MyOutputDir
  #define MyOutputDir "output"
#endif

[Setup]
; NOTE: The value of AppId uniquely identifies this application.
; Do not use the same AppId value in installers for other applications.
AppId={{B8F4E6A2-7C3D-4E91-9A2B-4D6F8E1C3A5B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
AppCopyright=Copyright (C) 2026 {#MyAppPublisher}

; Version info embedded into the Setup executable
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCopyright=Copyright (C) 2026 {#MyAppPublisher}

; OS & Architecture
MinVersion=10.0
#if MyArch == "x86"
ArchitecturesAllowed=x86compatible x64compatible
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

; Privileges & Install Location (WinClean requires Administrator privileges)
PrivilegesRequired=admin
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes

; Output & Compression
OutputDir={#MyOutputDir}
OutputBaseFilename=WinClean-Setup-v{#MyAppVersion}-win-{#MyArch}
SetupIconFile=..\src\frm_cleanup\Resources\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

; Add/Remove Programs & Running Instance Handling
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
AppMutex=Local\frm_cleanup_WinClean_SingleInstance
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
english.RemoveUserDataPrompt=Do you also want to remove WinClean settings, logs, and registry backups stored in:%n%1?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#MySourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
; Clean up scheduled tasks created by WinClean if the user enabled auto-start or auto-clean
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""WinCleanAutoStart"" /F"; Flags: runhidden; RunOnceId: "RemoveWinCleanAutoStartTask"
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""WinCleanAutoClean"" /F"; Flags: runhidden; RunOnceId: "RemoveWinCleanAutoCleanTask"

[UninstallDelete]
; Clean up any temporary updater files left behind in the install folder
Type: files; Name: "{app}\WinClean.exe.old"
Type: files; Name: "{app}\WinClean.exe.bak"
Type: files; Name: "{app}\WinClean.exe.new"

[Code]
procedure TerminateRunningWinClean();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM WinClean.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if CheckForMutexes('Local\frm_cleanup_WinClean_SingleInstance') then
    TerminateRunningWinClean();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if CheckForMutexes('Local\frm_cleanup_WinClean_SingleInstance') then
      TerminateRunningWinClean();
    RegDeleteValue(HKCU, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'WinClean');
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\WinClean');
    if DirExists(DataDir) and (not UninstallSilent) then
    begin
      if MsgBox(FmtMessage(CustomMessage('RemoveUserDataPrompt'), [DataDir]),
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
