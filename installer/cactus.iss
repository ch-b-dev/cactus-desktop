; Built by tools/make-installer.ps1, which gives Version, Source and Output.
; Installs for one Windows user, so it needs no administrator.

#ifndef AppName
  #define AppName "Cactus Desktop"
  #define AppGuid "7D0C7A8B-5B0E-4C57-9E6B-2C1F0A6D3E41"
  #define LinkType "CactusDesktop.Link"
  #define DataFolder "Cactus Desktop"
#endif

[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#Version}
AppPublisher=ch-b_dev
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Output}
OutputBaseFilename=Cactus-Desktop-{#Version}-setup
SetupIconFile=..\src\Cactus.Desktop\Assets\cactus.ico
UninstallDisplayIcon={app}\Cactus.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Windows asks an open Cactus to close. It saves its tabs before.
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes

[Tasks]
Name: desktopicon; Description: "Add a shortcut to the desktop"; Flags: unchecked

[InstallDelete]
; Libraries of an older version that the new one doesn't have
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "third-party.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\Cactus.exe"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\Cactus.exe"; Tasks: desktopicon

[Registry]
; Lets the user choose Cactus as the default browser in the Windows settings. It never becomes that by itself.
#define Client "Software\Clients\StartMenuInternet\" + AppName
#define Capabilities Client + "\Capabilities"
Root: HKCU; Subkey: "Software\Classes\{#LinkType}"; ValueType: string; ValueData: "{#AppName} link"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\{#LinkType}"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\{#LinkType}\DefaultIcon"; ValueType: string; ValueData: "{app}\Cactus.exe,0"
Root: HKCU; Subkey: "Software\Classes\{#LinkType}\shell\open\command"; ValueType: string; ValueData: """{app}\Cactus.exe"" --link ""%1"""
Root: HKCU; Subkey: "{#Client}"; ValueType: string; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "{#Client}\DefaultIcon"; ValueType: string; ValueData: "{app}\Cactus.exe,0"
Root: HKCU; Subkey: "{#Client}\shell\open\command"; ValueType: string; ValueData: """{app}\Cactus.exe"""
Root: HKCU; Subkey: "{#Capabilities}"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"
Root: HKCU; Subkey: "{#Capabilities}"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "A lightweight, privacy-focused browser"
Root: HKCU; Subkey: "{#Capabilities}"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\Cactus.exe,0"
Root: HKCU; Subkey: "{#Capabilities}\StartMenu"; ValueType: string; ValueName: "StartMenuInternet"; ValueData: "{#AppName}"
Root: HKCU; Subkey: "{#Capabilities}\URLAssociations"; ValueType: string; ValueName: "http"; ValueData: "{#LinkType}"
Root: HKCU; Subkey: "{#Capabilities}\URLAssociations"; ValueType: string; ValueName: "https"; ValueData: "{#LinkType}"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "{#Capabilities}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Cactus.exe"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
; After an update that Cactus started itself. The names are the same as in AppUpdate.cs.
Filename: "{app}\Cactus.exe"; Parameters: "{code:Arguments}"; Flags: nowait skipifnotsilent; Check: Relaunches

[Code]
function Relaunches: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/RELAUNCH') = 0 then Result := True;
end;

function Arguments(Unused: String): String;
begin
  Result := ExpandConstant('{param:DATAFOLDER|}');
  if Result <> '' then Result := '"--data-folder=' + Result + '"';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep <> usPostUninstall then exit;
  Data := ExpandConstant('{localappdata}\{#DataFolder}');
  { Without a question, for example in a silent uninstall, the data stays }
  if DirExists(Data) and not UninstallSilent then
    if MsgBox('Also delete your bookmarks, history, sign-ins and settings of {#AppName}?' + #13#10#13#10 +
        'Choose No to keep them for a later installation.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(Data, True, True, True);
end;
