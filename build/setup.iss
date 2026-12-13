; Inno Setup 6 – Installer für FT-991A Manager
; Bauen: powershell -File build\release.ps1   (übergibt /DAppVersion=x.y.z)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppName      "FT-991A Manager"
#define AppExe       "FT991A-Manager.exe"
#define AppPublisher "DG1MLK"
#define AppUrl       "https://github.com/dg1mlk/FT991A-Manager"

[Setup]
AppId={{6F3D2A6E-8B1C-4F6E-9A57-2E1C0D991A01}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installation ohne Administratorrechte möglich (Benutzer kann im Dialog wählen)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
LicenseFile=..\LICENSE
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\dist
OutputBaseFilename=FT991A-Manager-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=110
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes
RestartApplications=yes
ShowLanguageDialog=auto

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
de.NetMissing=FT-991A Manager benötigt die „.NET 10 Desktop Runtime“ (x64) von Microsoft, kostenlos.%n%nDownload-Seite jetzt öffnen? Dort „.NET Desktop Runtime 10 – Windows x64“ installieren und danach dieses Setup erneut starten.
en.NetMissing=FT-991A Manager requires the free Microsoft ".NET 10 Desktop Runtime" (x64).%n%nOpen the download page now? Install ".NET Desktop Runtime 10 – Windows x64" there and then run this setup again.
de.LaunchApp=FT-991A Manager jetzt starten
en.LaunchApp=Launch FT-991A Manager now
fr.NetMissing=FT-991A Manager nécessite le « .NET 10 Desktop Runtime » (x64) gratuit de Microsoft.%n%nOuvrir la page de téléchargement maintenant ? Installez « .NET Desktop Runtime 10 – Windows x64 », puis relancez cette installation.
fr.LaunchApp=Lancer FT-991A Manager maintenant
es.NetMissing=FT-991A Manager necesita el «.NET 10 Desktop Runtime» (x64) gratuito de Microsoft.%n%n¿Abrir ahora la página de descarga? Instale «.NET Desktop Runtime 10 – Windows x64» y vuelva a ejecutar este instalador.
es.LaunchApp=Iniciar FT-991A Manager ahora
it.NetMissing=FT-991A Manager richiede il «.NET 10 Desktop Runtime» (x64) gratuito di Microsoft.%n%nAprire ora la pagina di download? Installare «.NET Desktop Runtime 10 – Windows x64» e poi rieseguire questa installazione.
it.LaunchApp=Avvia FT-991A Manager ora

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\bin\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
; Nach einem Update (stille Installation) Programm wieder starten
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

[Code]
const
  RuntimeUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';

{ .NET 10 Desktop Runtime (x64) installiert? }
function HasDesktopRuntime10(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    try
      repeat
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then Result := True;
      until Result or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not HasDesktopRuntime10() then
  begin
    if MsgBox(CustomMessage('NetMissing'), mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', RuntimeUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;

{ Sprache der Installation als Programmsprache übernehmen, falls noch keine gewählt ist }
procedure CurStepChanged(CurStep: TSetupStep);
var
  LangFile: String;
begin
  if CurStep = ssPostInstall then
  begin
    LangFile := ExpandConstant('{userappdata}\FT991A-Backup\language.txt');
    if not FileExists(LangFile) then
    begin
      ForceDirectories(ExtractFileDir(LangFile));
      SaveStringToFile(LangFile, ActiveLanguage(), False);
    end;
  end;
end;
