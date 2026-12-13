#ifndef PublishDir
  #define PublishDir "..\publish\RiseMonitor"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8A58061F-B5A2-4983-BC36-848375831829}
AppName=Diviia Monitör
AppVerName=Diviia Monitör
AppPublisher=Diviia
DefaultDirName={autopf}\Diviia Monitör
DefaultGroupName=Diviia Monitör
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\RiseMonitor.exe
OutputDir={#OutputDir}
OutputBaseFilename=Diviia_Monitor_Setup_x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19045
CloseApplications=yes
AppMutex=Local\RiseMonitor2.Interactive
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Masaüstü kısayolu oluştur"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Diviia Monitör"; Filename: "{app}\RiseMonitor.exe"
Name: "{autodesktop}\Diviia Monitör"; Filename: "{app}\RiseMonitor.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\RiseMonitor.exe"; Description: "Diviia Monitör'ü aç"; Flags: postinstall nowait skipifsilent runascurrentuser

[UninstallRun]
Filename: "{app}\RiseMonitor.exe"; Parameters: "--remove-network-rule"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "RemovePrivateLanRule"

[Code]
procedure DeleteLegacyRule;
var ExitCode: Integer;
begin
  Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="Rise Monitor 2 - Private LAN"', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then DeleteLegacyRule;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then DeleteLegacyRule;
end;
