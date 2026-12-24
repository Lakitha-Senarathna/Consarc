#define MyAppName "TruckMate"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "RIOCOCO"
#define MyAppExeName "TruckMate.Presentation.Wpf.exe"

[Setup]
AppId={{6F1F4F6B-9FC1-47B9-B2BE-5BE8E1516312}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\TruckMate
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=.
OutputBaseFilename=TruckMateSetup
SetupIconFile=..\TruckMate.Presentation.Wpf\Assets\Truck_Mate_Logo.ico
UninstallDisplayIcon={app}\Assets\Truck_Mate_Logo.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Excludes: "appsettings.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\publish\win-x64\appsettings.json"; DestDir: "{app}"; Flags: ignoreversion onlyifdoesntexist

[Dirs]
Name: "{commonappdata}\TruckMate"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Database"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Config"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Exports"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Logs"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\PDF"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Backups"; Permissions: users-modify
Name: "{commonappdata}\TruckMate\Backups\Database"; Permissions: users-modify

[Icons]
Name: "{autoprograms}\TruckMate\TruckMate"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\Truck_Mate_Logo.ico"
Name: "{autodesktop}\TruckMate"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\Truck_Mate_Logo.ico"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function LocalDbAvailable(): Boolean;
var
  ResultCode: Integer;
begin
  Result :=
    FileExists(ExpandConstant('{pf}\Microsoft SQL Server\160\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf}\Microsoft SQL Server\150\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf}\Microsoft SQL Server\140\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf}\Microsoft SQL Server\130\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf32}\Microsoft SQL Server\160\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf32}\Microsoft SQL Server\150\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf32}\Microsoft SQL Server\140\Tools\Binn\SqlLocalDB.exe')) or
    FileExists(ExpandConstant('{pf32}\Microsoft SQL Server\130\Tools\Binn\SqlLocalDB.exe'));

  if not Result then
    Result := Exec('cmd.exe', '/C where sqllocaldb.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not LocalDbAvailable() then
    MsgBox('TruckMate requires SQL Server LocalDB. Install SQL Server Express LocalDB before launching TruckMate, or contact support.', mbInformation, MB_OK);
end;
