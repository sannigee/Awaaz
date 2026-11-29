; Installer for Awaaz by Sohail.
; Build: publish the app to ..\dist\app (see build-installer.ps1), then compile this file with ISCC.
; Installs per user (no admin rights needed) and ships Urdu fast, so dictation works offline from the start.
; Urdu accurate is downloaded by the app the first time "Further accurate" is used.

#define AppName "Awaaz"
; Keep in step with <Version> in src\Awaaz.Desktop\Awaaz.Desktop.csproj.
#define AppVersion "1.2.0"
#define ModelDir GetEnv("LOCALAPPDATA") + "\Awaaz\models"

[Setup]
AppId={{6B0E7C1E-3A5F-4D7B-9C2E-A1A2A3A4A5A6}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName=Awaaz by Sohail {#AppVersion}
AppPublisher=Sohail
AppCopyright=(c) 2026 Sohail
DefaultDirName={autopf}\Awaaz
DefaultGroupName=Awaaz
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=Awaaz-Setup-{#AppVersion}
Compression=lzma2/fast
SolidCompression=no
UninstallDisplayIcon={app}\Awaaz.exe
UninstallDisplayName=Awaaz by Sohail
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Desktop par shortcut banayein"; GroupDescription: "Shortcuts:"

[Files]
; App (self-contained .NET, so nothing else has to be installed). Native libraries for other systems are left out.
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion; \
  Excludes: "\runtimes\linux-*,\runtimes\macos-*,\runtimes\win-arm64,\runtimes\win-x86,\runtimes\vulkan\linux-x64,\cs,\de,\es,\fr,\it,\ja,\ko,\pl,\pt-BR,\ru,\tr,\zh-Hans,\zh-Hant"
; Models: already compressed, so stored as they are.
Source: "{#ModelDir}\ggml-small-urdu-q8_0.bin"; DestDir: "{app}\models"; Flags: nocompression ignoreversion
; WebView2 runtime bootstrapper, run only when the runtime is missing (needs internet then).
Source: "..\dist\redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsWebView2

[Icons]
Name: "{group}\Awaaz"; Filename: "{app}\Awaaz.exe"
Name: "{group}\Uninstall Awaaz"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Awaaz"; Filename: "{app}\Awaaz.exe"; Tasks: desktopicon

[Run]
Filename: "{tmp}\MicrosoftEdgeWebview2Setup.exe"; Parameters: "/silent /install"; StatusMsg: "WebView2 install ho raha hai..."; Check: NeedsWebView2; Flags: waituntilterminated
Filename: "{app}\Awaaz.exe"; Description: "Awaaz abhi kholein"; Flags: nowait postinstall skipifsilent

[Code]
const
  WebView2Key = '\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasVersion(Root: Integer; Key: String): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, Key, 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0');
end;

function NeedsWebView2: Boolean;
begin
  Result := not (HasVersion(HKLM, 'SOFTWARE\WOW6432Node' + WebView2Key)
              or HasVersion(HKLM, 'SOFTWARE' + WebView2Key)
              or HasVersion(HKCU, 'Software' + WebView2Key));
end;
