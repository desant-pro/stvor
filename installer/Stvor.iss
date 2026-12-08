; Build with Inno Setup 6. Version comes from the actual packaged executable.
#ifndef AppSource
  #define AppSource SourcePath + "..\release\Створ.exe"
#endif
#define AppVersion GetStringFileInfo(AppSource, "ProductVersion")
#define AppFileVersion GetVersionNumbersString(AppSource)
#define AppExeName "Створ.exe"
#define ProjectProgId "Stvor.Project.Installed"

[Setup]
AppId={{9287C7C0-4E93-4D86-9789-496A67B823FA}
AppName=Створ
AppVersion={#AppVersion}
AppVerName=Створ {#AppVersion}
DefaultDirName={localappdata}\Programs\Stvor
DefaultGroupName=Створ
DisableDirPage=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\release
OutputBaseFilename=Створ-{#AppVersion}-Setup
SetupIconFile=..\src\GidrNext\Assets\stvor.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName=Створ
VersionInfoVersion={#AppFileVersion}
VersionInfoDescription=Установщик Створ
VersionInfoProductName=Створ
VersionInfoProductVersion={#AppVersion}
Compression=lzma2
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousTasks=yes
InfoBeforeFile=Установка.txt

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Ярлыки:"
Name: "fileassoc"; Description: "Зарегистрировать Створ для открытия проектов .gidro"; GroupDescription: "Файлы проектов:"

[Files]
Source: "{#AppSource}"; DestDir: "{app}"; DestName: "{#AppExeName}"; Flags: ignoreversion
Source: "Установка.txt"; DestDir: "{app}"; DestName: "Прочитайте меня.txt"; Flags: ignoreversion
Source: "..\src\GidrNext\Assets\Fonts\*-OFL.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\Створ"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "Гидрологические расчёты и инженерная графика"
Name: "{group}\Удалить Створ"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Створ"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon; Comment: "Гидрологические расчёты и инженерная графика"

[Registry]
; Installed registration has its own identity, so uninstall does not remove a portable copy's registration.
Root: HKCU; Subkey: "Software\Classes\{#ProjectProgId}"; ValueType: string; ValueData: "Проект Створ"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\{#ProjectProgId}"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "Проект Створ"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\{#ProjectProgId}\DefaultIcon"; ValueType: string; ValueData: """{app}\{#AppExeName}"",0"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\{#ProjectProgId}\shell\open\command"; ValueType: string; ValueData: """{app}\{#AppExeName}"" ""%1"""; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.gidro\OpenWithProgids"; ValueType: string; ValueName: "{#ProjectProgId}"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty; Tasks: fileassoc
; Respect an existing choice; only supply a default on a machine without one.
Root: HKCU; Subkey: "Software\Classes\.gidro"; ValueType: string; ValueData: "{#ProjectProgId}"; Flags: createvalueifdoesntexist uninsdeletekeyifempty; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Stvor\InstalledCapabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Створ"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Stvor\InstalledCapabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Гидрологические расчёты и инженерная графика"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Stvor\InstalledCapabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\{#AppExeName}"",0"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Stvor\InstalledCapabilities\FileAssociations"; ValueType: string; ValueName: ".gidro"; ValueData: "{#ProjectProgId}"; Tasks: fileassoc
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Створ.Setup"; ValueData: "Software\Stvor\InstalledCapabilities"; Flags: uninsdeletevalue; Tasks: fileassoc

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Запустить Створ"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  CurrentProgId: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if RegQueryStringValue(HKCU, 'Software\Classes\.gidro', '', CurrentProgId) then
      if CurrentProgId = '{#ProjectProgId}' then
        RegDeleteValue(HKCU, 'Software\Classes\.gidro', '');
  end;
end;

// Deliberately no wildcard deletion: user projects and backups survive uninstall.
