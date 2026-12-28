[Setup]
AppId=OliBomby.Karaokous
AppName=Karaokous
AppVersion={#GetEnv("APP_VERSION")}
AppPublisher=OliBomby
AppPublisherURL=https://github.com/OliBomby/Karaokous
DefaultDirName={localappdata}\Programs\Karaokous
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\Karaokous.exe
SetupIconFile=..\Karaokous\Desktop\Karaokous.ico
OutputDir=..\artifacts
OutputBaseFilename={#GetEnv("PACKAGE")}
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\Karaokous\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Karaokous"; Filename: "{app}\Karaokous.exe"
Name: "{userdesktop}\Karaokous"; Filename: "{app}\Karaokous.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Karaokous.exe"; Description: "{cm:LaunchProgram,Karaokous}"; Flags: nowait postinstall skipifsilent
