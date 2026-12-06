#define AppName "PCNemu-kun"
#define AppExe "PCNemu-kun.exe"
#ifndef PublishDir
#define PublishDir "..\..\publish-pcnemu-kun"
#endif

[Setup]
AppId={{04AE6BF0-4D1B-4240-974B-7F0553CBA5C7}
AppName={#AppName}
AppVersion={#GetFileVersion(PublishDir + "\" + AppExe)}
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
SetupMutex=Local\PCNemu-kun-Setup
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\PCNemuNemu\Assets\PCNemuNemu.ico
OutputDir=..\..\..\outputs
OutputBaseFilename=PCNemu-kun_Setup_win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "ChineseSimplified.isl"

[CustomMessages]
ja.AppMustBeClosed=PCNemu-kun が起動中です。通知領域のアイコンから「終了」してから、もう一度お試しください。
en.AppMustBeClosed=PCNemu-kun is running. Quit it from the notification area, then try again.
zh.AppMustBeClosed=PCNemu-kun 正在运行。请从通知区域退出应用后重试。

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.db,*.db-shm,*.db-wal"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  AppInstanceMutex = 'Local\PCNemuNemu-SingleInstance';
  StartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  StartupName = 'PCNemu-kun';
  LegacyStartupName = 'PCNemuNemu';

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  { Check after language selection so even upgrades start with the language dialog. }
  Result := '';
  if CheckForMutexes(AppInstanceMutex) then
    Result := CustomMessage('AppMustBeClosed');
end;

function InitializeUninstall: Boolean;
begin
  Result := not CheckForMutexes(AppInstanceMutex);
  if not Result then
    SuppressibleMsgBox(CustomMessage('AppMustBeClosed'), mbError, MB_OK, IDOK);
end;

function InstalledStartupCommand: String;
begin
  Result := '"' + ExpandConstant('{app}\{#AppExe}') + '" --minimized';
end;

procedure UpdateExistingStartup(const Name, ExeName: String);
var
  Command, Suffix: String;
begin
  Suffix := '\' + Lowercase(ExeName) + '" --minimized';
  if RegQueryStringValue(HKCU, StartupKey, Name, Command) and
     (Copy(Command, 1, 1) = '"') and
     (CompareText(Copy(Command, Length(Command) - Length(Suffix) + 1, Length(Suffix)), Suffix) = 0) then
  begin
    if not RegWriteStringValue(HKCU, StartupKey, Name, InstalledStartupCommand) then
      Log('Could not update the existing PCNemu-kun startup entry.');
  end;
end;

procedure RemoveInstalledStartup(const Name: String);
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, StartupKey, Name, Command) and
     (CompareText(Command, InstalledStartupCommand) = 0) then
  begin
    if not RegDeleteValue(HKCU, StartupKey, Name) then
      Log('Could not remove the PCNemu-kun startup entry.');
  end;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step = ssPostInstall then
  begin
    UpdateExistingStartup(StartupName, '{#AppExe}');
    UpdateExistingStartup(LegacyStartupName, 'PCNemuNemu.exe');
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usPostUninstall then
  begin
    RemoveInstalledStartup(StartupName);
    RemoveInstalledStartup(LegacyStartupName);
  end;
end;
