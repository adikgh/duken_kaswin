; Berik Duken касса орнатқышы (Inno Setup 6). Windows 7 SP1, 8.1, 10, 11.
; Жинау: build.ps1 (Release + осы скрипт). Нәтиже: installer\out\BerikKassa-Setup-<ver>.exe

#define AppVer GetEnv("BERIK_VER")
#if AppVer == ""
  #define AppVer "0.1.0"
#endif

[Setup]
AppId={{6C1C1C8E-5B0E-4E7B-9A51-BE81D0CA55A1}
AppName=Berik Duken Касса
AppVersion={#AppVer}
AppPublisher=Berik
DefaultDirName={autopf}\BerikKassa
DefaultGroupName=Berik
UninstallDisplayIcon={app}\BerikKassa.exe
OutputDir=out
OutputBaseFilename=BerikKassa-Setup-{#AppVer}
Compression=lzma2
SolidCompression=yes
MinVersion=6.1sp1
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "..\src\BerikKassa\bin\Release\net48\*"; Excludes: "*.pdb"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Dirs]
; Жергілікті база мен баптаулар: кез келген Windows қолданушысы жаза алсын
Name: "{commonappdata}\BerikKassa"; Permissions: users-modify

[Icons]
Name: "{group}\Berik Касса"; Filename: "{app}\BerikKassa.exe"
Name: "{autodesktop}\Berik Касса"; Filename: "{app}\BerikKassa.exe"

[Run]
Filename: "{app}\BerikKassa.exe"; Description: "Кассаны ашу"; Flags: nowait postinstall skipifsilent

[Code]
// .NET Framework 4.8 керек (Win10 1903+ және Win11-де бар; Win7/8.1-де бөлек орнатылады)
function HasNet48: Boolean;
var r: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', r) and (r >= 528040);
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not HasNet48 then
  begin
    MsgBox('Бұл компьютерде .NET Framework 4.8 жоқ.' + #13#10 +
      'Microsoft сайтынан орнатыңыз: https://dotnet.microsoft.com/download/dotnet-framework/net48' + #13#10 +
      'Windows 7-де алдымен SP1 және KB4474419, KB4490628 жаңартулары керек.', mbError, MB_OK);
    Result := False;
  end;
end;
