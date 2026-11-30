#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{1C9C4B28-7B7D-4F86-9C3F-553EAEB16B77}
AppName=KEMTIZ Emulator
AppVersion={#AppVersion}
AppPublisher=KEMTIZ
DefaultDirName={localappdata}\Programs\KEMTIZ Emulator
DefaultGroupName=KEMTIZ Emulator
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64
OutputDir=Output
OutputBaseFilename=Kemtiz-Emulator-Setup-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\KemtizEmulator.exe
SetupLogging=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные задачи:"; Flags: checkedonce

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}\Docs"; Flags: ignoreversion

[Icons]
Name: "{group}\KEMTIZ Emulator"; Filename: "{app}\KemtizEmulator.exe"
Name: "{autodesktop}\KEMTIZ Emulator"; Filename: "{app}\KemtizEmulator.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\KemtizEmulator.exe"; Description: "Запустить KEMTIZ Emulator"; Flags: postinstall nowait skipifsilent
