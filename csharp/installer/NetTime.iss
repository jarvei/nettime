; NetTime 3.0.0 - Inno Setup installer script
; Build the applications first with ..\build.ps1 (creates ..\publish\*).

#define AppName "NetTime"
#define AppVersion "3.0.0"
#define AppPublisher "NetTime contributors"

[Setup]
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\NetTime
DefaultGroupName=NetTime
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=dist
OutputBaseFilename=NetTime-{#AppVersion}-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\NetTime.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "..\publish\NetTime.App\NetTime.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\NetTime.Service\NetTime.Service.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\NetTime.ServiceConfig\NetTime.ServiceConfig.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\assets\Servers.ini"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; DestName: "README.md"; Flags: ignoreversion

[Icons]
Name: "{group}\NetTime"; Filename: "{app}\NetTime.exe"
Name: "{group}\NetTime Service Configuration"; Filename: "{app}\NetTime.ServiceConfig.exe"
Name: "{group}\Uninstall NetTime"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\NetTime.ServiceConfig.exe"; Parameters: """{app}"""; StatusMsg: "Configuring the NetTime service..."; Flags: waituntilterminated skipifsilent

[UninstallRun]
Filename: "{app}\NetTime.ServiceConfig.exe"; Parameters: "--uninstall ""{app}"""; Flags: runhidden waituntilterminated skipifdoesntexist

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\NetTime"
