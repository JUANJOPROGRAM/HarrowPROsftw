; Instalador de Harrow Studio (Inno Setup 6).
; No lo compiles a mano: usa scripts\build-installer.ps1, que publica la app y pasa la versión y las rutas.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

; Se pueden cambiar desde fuera para probar el instalador sin tocar la app instalada.
#ifndef AppName
  #define AppName "Harrow Studio"
#endif
#ifndef AppKey
  #define AppKey "HarrowStudio"
#endif
#define AppExe "HarrowStudio.Desktop.exe"
#define OldKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppKey

[Setup]
AppId={#AppKey}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Harrow Studio
AppPublisherURL=https://github.com/JUANJOPROGRAM/HarrowPROsftw
AppUpdatesURL=https://github.com/JUANJOPROGRAM/HarrowPROsftw/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={code:InstallDir}
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
; El actualizador de la app busca exactamente este nombre en cada versión de GitHub.
OutputBaseFilename=HarrowStudioSetup
SetupIconFile=..\assets\harrow-studio.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un icono en el escritorio"; GroupDescription: "Accesos directos:"

[InstallDelete]
; Resto de la primera versión, que se desinstalaba con un script.
Type: files; Name: "{app}\Uninstall-HarrowStudio.ps1"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; Las versiones hasta la 0.1.2 tenían su propia entrada de desinstalación: se retira para no salir dos veces.
Root: HKCU; Subkey: "{#OldKey}"; Flags: deletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir {#AppName} ahora"; Flags: nowait postinstall skipifsilent
; Actualización desde la propia app (/UPDATE): se vuelve a abrir sola.
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: IsAppUpdate

[Code]
function IsAppUpdate: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/UPDATE') = 0 then
      Result := True;
end;

// Carpeta de una instalación anterior al cambio de instalador. Las versiones hasta la 0.1.2
// la pasan con --install-path; si no, se lee de su entrada de desinstalación.
function InstallDir(Param: String): String;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to ParamCount - 1 do
    if CompareText(ParamStr(I), '--install-path') = 0 then
      Result := ParamStr(I + 1);
  if Result = '' then
    RegQueryStringValue(HKCU, '{#OldKey}', 'InstallLocation', Result);
  if Result = '' then
    Result := ExpandConstant('{localappdata}\Programs\{#AppName}');
end;

// La app lanza este instalador y se cierra; aquí se espera a que termine de guardar.
function InitializeSetup: Boolean;
var
  Tries: Integer;
begin
  Tries := 0;
  if IsAppUpdate then
    while CheckForMutexes('HarrowStudio.Running') and (Tries < 60) do
    begin
      Sleep(500);
      Tries := Tries + 1;
    end;
  Result := True;
end;
