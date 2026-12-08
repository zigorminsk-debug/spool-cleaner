; Inno Setup script for Spool Cleaner.
; Build a local setup.exe:  iscc installer\SpoolCleaner.iss
; CI overwrites installer\settings.iss with the version / RID / architecture it builds.

#include "settings.iss"

#define AppName "Spool Cleaner"
#define AppExeName "SpoolCleaner.exe"
#define ServiceName "SpoolCleaner"
#if SourceDir == ""
  #define SourceDir "..\publish\" + Rid
#endif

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
DisableDirPage=no
OutputDir=..\dist
OutputBaseFilename=SpoolCleaner-Setup-{#Rid}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
LicenseFile=..\LICENSE
ArchitecturesAllowed={#Arch}
ArchitecturesInstallIn64BitMode={#Arch}
MinVersion=10.0
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
VersionInfoVersion={#AppVersion}
VersionInfoCompany=Spool Cleaner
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
; The published exe is renamed to a friendly name; every other published file is copied as is.
Source: "{#SourceDir}\spoolcleaner.exe"; DestDir: "{app}"; DestName: "{#AppExeName}"; Flags: ignoreversion
; Any extra files the publish step may produce (single-file build usually has none).
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "appsettings.json,spoolcleaner.exe"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist
; Settings are only written on a fresh install, so a user's changes survive an upgrade.
Source: "..\src\SpoolCleaner\appsettings.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{group}\Папка с журналом"; Filename: "{sys}\explorer.exe"; Parameters: """{commonappdata}\SpoolCleaner\logs"""
Name: "{group}\Удалить {#AppName}"; Filename: "{uninstallexe}"

[Run]
; Register + start the Windows service from the elevated context of the setup.
Filename: "{app}\{#AppExeName}"; Parameters: "install"; StatusMsg: "Регистрация и запуск службы..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExeName}"; Parameters: "status"; Description: "Показать состояние службы"; Flags: postinstall shellexec nowait skipifsilent
Filename: "{sys}\explorer.exe"; Parameters: """{commonappdata}\SpoolCleaner\logs"""; Description: "Открыть папку с журналом"; Flags: postinstall nowait skipifsilent unchecked; Tasks: openlog

[UninstallRun]
; Stop + remove the service before the files are deleted.
Filename: "{app}\{#AppExeName}"; Parameters: "uninstall"; RunOnceId: "RemoveSpoolCleanerService"; Flags: runhidden waituntilterminated

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  { Force the modern wizard, never fall back to the classic one. }
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { An upgrade cannot overwrite a running exe, so stop an existing service first. }
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1500);
  Result := '';
end;
