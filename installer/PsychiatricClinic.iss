#define MyAppName "Psychiatric Clinic"
#ifndef AppVersion
  #define AppVersion "0.5.4"
#endif

[Setup]
AppId={{71D9D9C4-0D90-4A86-9EA0-ED1C1A36C5B2}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppPublisher=Psychiatric Clinic
DefaultDirName={localappdata}\Programs\PsychiatricClinic
DefaultGroupName=Psychiatric Clinic
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=out
OutputBaseFilename=PsychiatricClinic-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Clinic.Desktop\Assets\PsychiatricClinic.ico
UninstallDisplayIcon={app}\PsychiatricClinic.exe
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
VersionInfoVersion={#AppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "..\publish\windows-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Psychiatric Clinic"; Filename: "{app}\PsychiatricClinic.exe"; WorkingDir: "{app}"; IconFilename: "{app}\PsychiatricClinic.exe"; IconIndex: 0
Name: "{autodesktop}\Psychiatric Clinic"; Filename: "{app}\PsychiatricClinic.exe"; WorkingDir: "{app}"; Tasks: desktopicon; IconFilename: "{app}\PsychiatricClinic.exe"; IconIndex: 0

[Run]
Filename: "{app}\PsychiatricClinic.exe"; Description: "Launch Psychiatric Clinic"; Flags: postinstall nowait skipifsilent
