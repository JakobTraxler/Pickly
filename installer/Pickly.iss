; ============================================================
;  Pickly - Inno Setup Skript
;  Wird von build-installer.bat aufgerufen (Version kommt aus der .csproj).
; ============================================================

#ifndef MyAppVersion
  #define MyAppVersion "2.0.0"
#endif

#define MyAppName      "Pickly"
#define MyAppPublisher "Jakob Traxler"
#define MyAppExeName   "Pickly.exe"

[Setup]
; Feste AppId: dadurch erkennt Windows Updates und ersetzt die alte Version sauber.
AppId={{8E4B6C2A-5D1F-4A7B-9C3E-2F6A1B8D9E40}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; Ohne Adminrechte installierbar (pro Benutzer); auf Wunsch für alle Benutzer.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
OutputDir=Output
OutputBaseFilename=Pickly-Setup-{#MyAppVersion}
SetupIconFile=..\src\UltraFastRawCuller.App\Assets\pickly.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Laufendes Pickly vor dem Update schließen
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Das komplette, eigenständige Programm (inkl. .NET) aus dem publish-Ordner
Source: "..\publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{#MyAppName} (Kompatibilitätsmodus)"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--software"; Comment: "Startet ohne Grafikkarten-Beschleunigung – falls das Fenster weiß bleibt"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
; Update aus Pickly heraus (still): danach gleich wieder starten
Filename: "{app}\{#MyAppExeName}"; Flags: nowait runasoriginaluser; Check: IsPicklyUpdate

; Hinweis: Bewertungen und Einstellungen liegen in %LocalAppData%\Pickly
; und bleiben beim Deinstallieren/Updaten erhalten.

[Code]
function IsPicklyUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:PICKLYUPDATE|0}') = '1');
end;
