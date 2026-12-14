; Windows installer of Gnomeworks (Inno Setup 7). Built by tools\build_installers.ps1, which passes:
;   /DAppVer=<version> /DStage=<exported program folder> /DIconFile=<icon.ico> /O<output folder>
; Installs for the current user (no administrator). Run again = upgrade in the same folder.
; Worlds and settings live in %APPDATA%\Gnomeworks: neither an upgrade nor the uninstaller touches them.

[Setup]
; The AppId ties upgrades to the installed copy: never change it.
AppId={{6F0B7C52-2C2B-4F0A-9B7E-8D1B5A0E41C7}
AppName=Gnomeworks
AppVersion={#AppVer}
AppVerName=Gnomeworks
AppPublisher=Gnomeworks
VersionInfoVersion={#AppVer}
DefaultDirName={autopf}\Gnomeworks
DefaultGroupName=Gnomeworks
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputBaseFilename=Gnomeworks-{#AppVer}-windows-setup
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\Gnomeworks.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
german.ConfirmUninstall=%1 wirklich entfernen?%n%nDeine Welten und Einstellungen bleiben erhalten.
english.ConfirmUninstall=Really remove %1?%n%nYour worlds and settings are kept.

[CustomMessages]
german.Upgrade=Upgrade von Version %1 auf %2. Welten und Einstellungen bleiben erhalten.
english.Upgrade=Upgrade from version %1 to %2. Worlds and settings are kept.
german.Repair=Version %1 ist schon installiert und wird neu installiert. Welten und Einstellungen bleiben erhalten.
english.Repair=Version %1 is already installed and will be installed again. Worlds and settings are kept.
german.Newer=Im Zielordner ist schon die neuere Version %1 installiert. Dieses Setup enthält Version %2.%n%nTrotzdem die ältere Version installieren?
english.Newer=The folder already holds the newer version %1. This setup contains version %2.%n%nInstall the older version anyway?
german.Kept=Abgebrochen: Die neuere Version bleibt installiert.
english.Kept=Cancelled: the newer version stays installed.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; .NET runtime and game code of the old version: only files of the game
Type: filesandordirs; Name: "{app}\data_Gnomeworks_windows_x86_64"

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Gnomeworks"; Filename: "{app}\Gnomeworks.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Gnomeworks"; Filename: "{app}\Gnomeworks.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Gnomeworks.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,Gnomeworks}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; files that the in-game updater may have added
Type: filesandordirs; Name: "{app}\data_Gnomeworks_windows_x86_64"

[Code]
function InstalledVersion: String;
var
  Lines: TArrayOfString;
  I: Integer;
begin
  Result := '';
  if LoadStringsFromFile(ExpandConstant('{app}\build_info.txt'), Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Pos('version=', Lines[I]) = 1 then
        Result := Trim(Copy(Lines[I], 9, 50));
end;

function IsNewer(const Old: String): Boolean;
var
  A, B: Int64;
begin
  Result := StrToVersion(Old, A) and StrToVersion('{#AppVer}', B) and (ComparePackedVersion(A, B) > 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Old: String;
begin
  Result := '';
  Old := InstalledVersion;
  if (Old <> '') and IsNewer(Old) then
    if SuppressibleMsgBox(FmtMessage(CustomMessage('Newer'), [Old, '{#AppVer}']), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
      Result := CustomMessage('Kept');
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  Old: String;
begin
  Old := InstalledVersion;
  Result := '';
  if Old = '{#AppVer}' then
    Result := FmtMessage(CustomMessage('Repair'), [Old]) + NewLine + NewLine
  else if Old <> '' then
    Result := FmtMessage(CustomMessage('Upgrade'), [Old, '{#AppVer}']) + NewLine + NewLine;
  Result := Result + MemoDirInfo;
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + NewLine + MemoTasksInfo;
end;
