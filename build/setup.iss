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

[CustomMessages]
de.NetMissing=Dieses Programm benötigt das .NET Framework 4.8 (in Windows 10/11 normalerweise enthalten).%nBitte über Windows Update nachinstallieren.
en.NetMissing=This program requires .NET Framework 4.8 (normally included in Windows 10/11).%nPlease install it via Windows Update.
de.LaunchApp=FT-991A Manager jetzt starten
en.LaunchApp=Launch FT-991A Manager now

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\bin\{#AppExe}";   DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\NOTICE.txt";  DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\README.md";   DestDir: "{app}"; Flags: ignoreversion isreadme

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
; Nach einem Update (stille Installation) Programm wieder starten
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

[Code]
function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
  Result := True;
  if not RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) or (Release < 528040) then
  begin
    MsgBox(CustomMessage('NetMissing'), mbError, MB_OK);
    Result := False;
  end;
end;
