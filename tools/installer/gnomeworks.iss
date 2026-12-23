; Windows installer of Gnomeworks (Inno Setup 7). Built by tools\build_installers.ps1, which passes:
;   /DAppVer=<version> /DStage=<exported program folder> /DIconFile=<icon.ico> /O<output folder>
; Installs for the current user (no administrator). Run again = upgrade in the same folder.
; Worlds and settings live in %APPDATA%\Gnomeworks: an upgrade never touches them; the uninstaller asks (0.49, default:
; keep; a silent removal keeps them) and always removes the leftovers of the in-game updater.

[Setup]
; The AppId ties upgrades to the installed copy: never change it.
AppId={{6F0B7C52-2C2B-4F0A-9B7E-8D1B5A0E41C7}
AppName=Gnomeworks
AppVersion={#AppVer}
AppVerName=Gnomeworks
AppPublisher=FreeSoccerHDX
AppPublisherURL=https://github.com/FreeSoccerHDX/TheGame
AppSupportURL=https://github.com/FreeSoccerHDX/TheGame/issues
AppUpdatesURL=https://github.com/FreeSoccerHDX/TheGame/releases
AppCopyright=Copyright (C) 2026 FreeSoccerHDX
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
german.ConfirmUninstall=%1 wirklich entfernen?%n%nNach deinen Welten und Einstellungen wirst du danach extra gefragt.
english.ConfirmUninstall=Really remove %1?%n%nYou will be asked about your worlds and settings afterwards.

[CustomMessages]
german.Upgrade=Upgrade von Version %1 auf %2. Welten und Einstellungen bleiben erhalten.
english.Upgrade=Upgrade from version %1 to %2. Worlds and settings are kept.
german.Repair=Version %1 ist schon installiert und wird neu installiert. Welten und Einstellungen bleiben erhalten.
english.Repair=Version %1 is already installed and will be installed again. Worlds and settings are kept.
german.Newer=Im Zielordner ist schon die neuere Version %1 installiert. Dieses Setup enthält Version %2.%n%nTrotzdem die ältere Version installieren?
english.Newer=The folder already holds the newer version %1. This setup contains version %2.%n%nInstall the older version anyway?
german.Kept=Abgebrochen: Die neuere Version bleibt installiert.
english.Kept=Cancelled: the newer version stays installed.
german.GameLanguage=Sprache des Spiels: Deutsch oder Englisch. Beim ersten Start gilt die Sprache des Systems, später die Wahl in den Optionen.
english.GameLanguage=Language of the game: English or German. The first start uses the language of the system, later your choice in the options.
german.DeleteWorlds=Gnomeworks ist entfernt.%n%nSollen auch deine Welten, Einstellungen, Mods und Sicherungen gelöscht werden? Das lässt sich nicht rückgängig machen.%n%nBei „Nein“ bleibt alles in diesem Ordner:%n%1
english.DeleteWorlds=Gnomeworks has been removed.%n%nDelete your worlds, settings, mods and backups as well? This cannot be undone.%n%nIf you choose "No", everything stays in this folder:%n%1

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
  Result := Result + CustomMessage('GameLanguage') + NewLine + NewLine + MemoDirInfo;
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + NewLine + MemoTasksInfo;
end;

// 0.49: leftovers of the in-game updater always go (downloads and program backups, no player data); worlds only on "Yes".
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data, Cache: String;
begin
  if CurUninstallStep <> usPostUninstall then
    exit;
  Data := ExpandConstant('{userappdata}\Gnomeworks');
  Cache := ExpandConstant('{localappdata}\Gnomeworks');
  DelTree(Cache + '\update', True, True, True);
  RemoveDir(Cache); // only when empty
  DelTree(Data + '\update', True, True, True);
  if DirExists(Data) then
    if SuppressibleMsgBox(FmtMessage(CustomMessage('DeleteWorlds'), [Data]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(Data, True, True, True);
end;
