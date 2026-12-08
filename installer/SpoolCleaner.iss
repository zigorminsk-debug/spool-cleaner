; Inno Setup script for Spool Cleaner.
; Compile: ISCC.exe /DAppVersion=1.0.2 /DRid=win-x64 /DArch=x64compatible installer\SpoolCleaner.iss

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef Rid
  #define Rid "win-x64"
#endif
#ifndef Arch
  #define Arch "x64compatible"
#endif

#define AppName "Spool Cleaner"
#define AppExe "SpoolCleaner.exe"
#define ServiceName "SpoolCleaner"
#define SourceDir "..\publish\" + Rid

[Setup]
AppId={{9C6E4B21-7E35-4C1A-9F0D-6B7A2D5C1E88}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Spool Cleaner
AppPublisherURL=https://github.com/zigorminsk-debug/spool-cleaner
AppSupportURL=https://github.com/zigorminsk-debug/spool-cleaner/issues
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=SpoolCleaner-Setup-{#AppVersion}-{#Rid}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed={#Arch}
ArchitecturesInstallIn64BitMode={#Arch}
MinVersion=10.0
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
CloseApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "openlog"; Description: "Открыть папку с журналом после установки"; GroupDescription: "Дополнительно:"; Flags: unchecked

[Files]
; Settings file is only written on a fresh install, so user changes survive an upgrade.
Source: "{#SourceDir}\spoolcleaner-*.exe"; DestDir: "{app}"; DestName: "SpoolCleaner.exe"; Flags: ignoreversion
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "appsettings.json,spoolcleaner-*.exe"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\appsettings.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{group}\Папка с журналом"; Filename: "{sys}\explorer.exe"; Parameters: """{commonappdata}\SpoolCleaner\logs"""
Name: "{group}\Удалить {#AppName}"; Filename: "{uninstallexe}"

[Run]
; Register + start the Windows service (elevated context of the setup).
Filename: "{app}\{#AppExe}"; Parameters: "install"; StatusMsg: "Регистрация и запуск службы..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Parameters: "status"; Description: "Показать состояние службы"; Flags: postinstall shellexec nowait skipifsilent
Filename: "{sys}\explorer.exe"; Parameters: """{commonappdata}\SpoolCleaner\logs"""; Description: "Открыть папку с журналом"; Flags: postinstall nowait skipifsilent unchecked; Tasks: openlog

[UninstallRun]
; Stop + remove the service before the files are deleted.
Filename: "{app}\{#AppExe}"; Parameters: "uninstall"; RunOnceId: "RemoveSpoolCleanerService"; Flags: runhidden waituntilterminated

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { An upgrade cannot overwrite a running exe, so stop an existing service first. }
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
  Result := '';
end;
