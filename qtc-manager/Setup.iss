[Setup]
AppId=HyperSearchQuantus
AppName=HyperSearch Quantus Mining
AppVersion=0.1.24
DefaultDirName={localappdata}\Programs\HyperSearchQuantus
DefaultGroupName=HyperSearch Quantus
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=HyperSearchQuantus-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\HyperSearchQuantus.exe
CloseApplications=yes
RestartApplications=no
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\HyperSearch Quantus"; Filename: "{app}\HyperSearchQuantus.exe"
Name: "{userdesktop}\HyperSearch Quantus"; Filename: "{app}\HyperSearchQuantus.exe"
[Run]
Filename: "{app}\HyperSearchQuantus.exe"; Description: "Открыть HyperSearch Quantus (майнинг не запустится автоматически)"; Flags: nowait postinstall skipifsilent unchecked
