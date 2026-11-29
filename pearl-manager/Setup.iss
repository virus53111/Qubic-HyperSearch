[Setup]
AppId=PearlMiningManager
AppName=Pearl Mining Manager
AppVersion=0.1.3
DefaultDirName={localappdata}\Programs\PearlMiningManager
DefaultGroupName=Pearl Mining Manager
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=PearlMiningManager-Setup
Compression=lzma2
SolidCompression=yes
UninstallDisplayIcon={app}\PearlMiningManager.exe
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Pearl Mining Manager"; Filename: "{app}\PearlMiningManager.exe"
Name: "{group}\Удалить Pearl Mining Manager"; Filename: "{uninstallexe}"

Name: "{userdesktop}\Pearl Mining Manager"; Filename: "{app}\PearlMiningManager.exe"
