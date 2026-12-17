#define MyAppName "Psychiatric Clinic"
#ifndef AppVersion
  #define AppVersion "0.5.4"
#endif

[Setup]
AppId={{71D9D9C4-0D90-4A86-9EA0-ED1C1A36C5B2}
AppName={cm:AppName}
AppVerName={cm:NameAndVersion,{cm:AppName},{#AppVersion}}
UninstallDisplayName={cm:AppName}
AppVersion={#AppVersion}
AppPublisher={cm:AppPublisher}
DefaultDirName={localappdata}\Programs\PsychiatricClinic
DefaultGroupName={cm:AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=out
OutputBaseFilename=PsychiatricClinic-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes
SetupIconFile=..\src\Clinic.Desktop\Assets\PsychiatricClinic.ico
UninstallDisplayIcon={app}\PsychiatricClinic.exe
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
VersionInfoVersion={#AppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Messages]
english.BeveledLabel=Psychiatric Clinic
arabic.BeveledLabel=عيادة الطب النفسي

[CustomMessages]
english.AppName=Psychiatric Clinic
arabic.AppName=عيادة الطب النفسي
english.AppPublisher=Psychiatric Clinic
arabic.AppPublisher=عيادة الطب النفسي
english.DesktopIconTask=Create a desktop shortcut
arabic.DesktopIconTask=إنشاء اختصار على سطح المكتب
english.AdditionalShortcuts=Additional shortcuts:
arabic.AdditionalShortcuts=اختصارات إضافية:
english.LaunchProgram=Launch Psychiatric Clinic
arabic.LaunchProgram=تشغيل تطبيق العيادة
english.StartMenuName=Psychiatric Clinic
english.NameAndVersion=%1 %2
arabic.StartMenuName=عيادة الطب النفسي
arabic.NameAndVersion=%1 — الإصدار %2

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalShortcuts}"; Flags: unchecked

[Files]
Source: "..\publish\windows-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{cm:StartMenuName}"; Filename: "{app}\PsychiatricClinic.exe"; WorkingDir: "{app}"; IconFilename: "{app}\PsychiatricClinic.exe"; IconIndex: 0
Name: "{autodesktop}\{cm:StartMenuName}"; Filename: "{app}\PsychiatricClinic.exe"; WorkingDir: "{app}"; Tasks: desktopicon; IconFilename: "{app}\PsychiatricClinic.exe"; IconIndex: 0

[Run]
Filename: "{app}\PsychiatricClinic.exe"; Description: "{cm:LaunchProgram}"; Flags: postinstall nowait skipifsilent
