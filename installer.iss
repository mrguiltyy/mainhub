; ============================================================
;  GuIlty Account Manager — Inno Setup 6 Installer Script
;  https://jrsoftware.org/isdl.php
; ============================================================

#define AppName      "GuIlty Account Manager"
#define AppVersion   "1.0.0"
#define AppPublisher "GuiltyHub"
#define AppURL       "https://guiltyhub.lol"
#define AppExe       "GuIltyAccountManager.exe"
#define SourceDir    "dist\publish"
#define OutputDir    "dist\installer"

; ── To add an icon:
;    1. Drop a .ico file into the project root (e.g. icon.ico)
;    2. Uncomment the SetupIconFile line below

[Setup]
; NOTE: Keep this AppId GUID fixed across releases — it identifies the app
; to Windows. If you change it, Windows thinks it's a different app.
AppId={{B4E1C7A3-92F0-4D8B-BE25-1A6D3F5E9C02}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/support
AppUpdatesURL={#AppURL}

; Where the app installs (no admin required — installs per-user)
DefaultDirName={localappdata}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes

; Output
OutputDir={#OutputDir}
OutputBaseFilename=GuIltyAccountManager-Setup-{#AppVersion}

; Appearance
WizardStyle=modern
WizardResizable=no
; SetupIconFile=icon.ico          ; ← Uncomment after adding icon.ico
; UninstallDisplayIcon={app}\{#AppExe}

; Compression (maximum — builds slower but much smaller download)
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
LZMADictionarySize=1048576

; Windows 10+ only, 64-bit
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; No UAC prompt (installs to user's AppData)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; Don't require admin — the app runs without elevated rights
; If you change DefaultDirName to {autopf} (Program Files), set this to admin
; PrivilegesRequired=admin

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon";   Description: "Create a &desktop shortcut";        GroupDescription: "Additional icons:"; Flags: unchecked
Name: "startupicon";   Description: "Launch GuIlty AM when Windows starts"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
; Main publish output — include everything recursively
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; Start Menu
Name: "{group}\{#AppName}";              Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}";    Filename: "{uninstallexe}"

; Desktop shortcut (optional — only if user ticked the task)
Name: "{autodesktop}\{#AppName}";        Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Windows startup entry (only if user ticked the task)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; \
    ValueType: string; ValueName: "{#AppName}"; \
    ValueData: """{app}\{#AppExe}"""; \
    Flags: uninsdeletevalue; Tasks: startupicon

[Run]
; Offer to launch the app after install
Filename: "{app}\{#AppExe}"; \
    Description: "Launch {#AppName} now"; \
    Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Clean up user data on uninstall (optional — comment out to keep user data)
; Type: filesandordirs; Name: "{localappdata}\GuIltyAccountManager"

[Code]
// ── Check Windows version ──────────────────────────────────────────────────
function InitializeSetup(): Boolean;
var
  Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);

  // Require Windows 10 build 17763+ (October 2018 Update)
  if (Version.Major < 10) or
     ((Version.Major = 10) and (Version.Build < 17763)) then
  begin
    MsgBox(
      'GuIlty Account Manager requires Windows 10 (version 1809) or later.' + #13#10 +
      'Please update Windows and try again.',
      mbCriticalError, MB_OK);
    Result := False;
  end
  else
    Result := True;
end;
