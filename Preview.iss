[Setup]
AppId=RITONA.WidgeTribePreview
AppName=WidgeTribe Preview
AppVersion=0.1.1
AppPublisher=RITONA
DefaultDirName={localappdata}\Programs\RITONA\WidgeTribePreview
DisableDirPage=yes
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\WidgeTribe.exe
SetupIconFile=App.ico
OutputDir=output
OutputBaseFilename=WidgeTribe-Preview-0.1.1-Setup
Compression=lzma2
WizardStyle=modern
DisableProgramGroupPage=yes
[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
[Files]
Source: "WidgeTribe.exe"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{userprograms}\WidgeTribe Preview"; Filename: "{app}\WidgeTribe.exe"
Name: "{userdesktop}\WidgeTribe Preview"; Filename: "{app}\WidgeTribe.exe"
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "RITONA.WidgeTribePreview"; Flags: uninsdeletevalue
[Run]
Filename: "{app}\WidgeTribe.exe"; Description: "WidgeTribe Preview"; Flags: nowait postinstall skipifsilent
