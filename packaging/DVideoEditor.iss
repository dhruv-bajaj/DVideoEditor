; Keep AppId stable across all releases so upgrades reuse the previous folder.
[Setup]
AppId={{8480080C-EEE5-4765-9A55-7A8E85A0791E}
AppName=DVideoEditor
AppVersion={#AppVersion}
AppPublisher=Dhruv Bajaj
AppPublisherURL=https://github.com/dhruv-bajaj/DVideoEditor
AppSupportURL=https://github.com/dhruv-bajaj/DVideoEditor/issues
AppUpdatesURL=https://github.com/dhruv-bajaj/DVideoEditor/releases/latest
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription=DVideoEditor for Windows x64
VersionInfoProductName=DVideoEditor
DefaultDirName={localappdata}\Programs\DVideoEditor
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
DisableProgramGroupPage=yes
AllowNoIcons=yes
DisableDirPage=auto
DisableWelcomePage=no
UsePreviousTasks=yes
SetupIconFile={#IconPath}
UninstallDisplayIcon={app}\DVideoEditor.exe
OutputBaseFilename=DVideoEditor-Setup
OutputDir={#OutputPath}
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#PayloadPath}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
Root: HKCU; Subkey: "Software\DVideoEditor"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.dvideo\OpenWithProgids"; ValueType: string; ValueName: "DVideoEditor.Project"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.dvideo"; ValueType: string; ValueData: "DVideoEditor.Project"; Flags: createvalueifdoesntexist uninsdeletevalue uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\DVideoEditor.Project"; ValueType: string; ValueData: "DVideoEditor project"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\DVideoEditor.Project\DefaultIcon"; ValueType: string; ValueData: """{app}\DVideoEditor.exe"",0"
Root: HKCU; Subkey: "Software\Classes\DVideoEditor.Project\shell\open\command"; ValueType: string; ValueData: """{app}\DVideoEditor.exe"" ""%1"""

[Icons]
Name: "{userprograms}\DVideoEditor"; Filename: "{app}\DVideoEditor.exe"; WorkingDir: "{app}"; Check: not WizardNoIcons
Name: "{userdesktop}\DVideoEditor"; Filename: "{app}\DVideoEditor.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\DVideoEditor.exe"; WorkingDir: "{app}"; Description: "Launch DVideoEditor"; Flags: postinstall nowait skipifsilent
