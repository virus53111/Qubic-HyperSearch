#ifndef BuildVersion
#define BuildVersion "0.1.8"
#endif
[Setup]
AppId={{A1BD7394-53A8-44E0-83A0-C19B77356A7B}
AppName=Qubic HyperSearch
AppVersion={#BuildVersion}
DefaultDirName={localappdata}\Programs\QubicHyperSearch
DefaultGroupName=Qubic HyperSearch
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=QubicHyperSearch-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\QubicHyperSearch.exe
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Qubic HyperSearch"; Filename: "{app}\QubicHyperSearch.exe"
Name: "{autodesktop}\Qubic HyperSearch"; Filename: "{app}\QubicHyperSearch.exe"
[Run]
Filename: "{app}\QubicHyperSearch.exe"; Description: "Open Qubic HyperSearch"; Flags: nowait postinstall skipifsilent

Filename: "{app}\QubicHyperSearch.exe"; Flags: nowait skipifnotsilent; Check: ShouldAutoReopen

[Code]
function ShouldAutoReopen: Boolean;
begin
  Result := ExpandConstant('{param:AUTOREOPEN|0}') = '1';
end;
