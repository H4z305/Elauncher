; Elauncher — per-user installer (no admin needed). Built by `build.ps1 -Package`.
#define AppName "Elauncher"
#ifndef AppVersion
  #define AppVersion "2.2.0"
#endif
#ifndef AppNumericVersion
  #define AppNumericVersion "2.2.0.0"
#endif

[Setup]
AppId={{B7A2D9E4-5C1F-4E6A-9D3B-7E1A0C4F2A11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Elauncher
AppPublisherURL=https://github.com/H4z305/Elauncher
AppSupportURL=https://github.com/H4z305/Elauncher
AppUpdatesURL=https://github.com/H4z305/Elauncher/releases
DefaultDirName={localappdata}\Programs\Elauncher
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\releases
OutputBaseFilename=Elauncher-Setup-{#AppVersion}
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\Elauncher.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
CloseApplicationsFilter=Elauncher.exe,EmilyLauncher.exe
RestartApplications=no
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductName={#AppName}

[Tasks]
Name: "startup"; Description: "Start Elauncher quietly with Windows (lives in the tray)"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\EmilyLauncher.exe"
Type: files; Name: "{app}\EmilyLauncher.dll"
Type: files; Name: "{app}\EmilyLauncher.deps.json"
Type: files; Name: "{app}\EmilyLauncher.runtimeconfig.json"

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Elauncher"; Filename: "{app}\Elauncher.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Elauncher"; \
  ValueData: """{app}\Elauncher.exe"" --tray"; Tasks: startup; Flags: uninsdeletevalue

[Run]
; silent installs are updates (or scripted): bring the launcher straight back, hidden in the tray.
; Elauncher says what the user wants with /ELAUNCHER=show (open the window) or /ELAUNCHER=none (they are quitting).
Filename: "{app}\Elauncher.exe"; Parameters: "--tray"; Check: AfterUpdate('tray'); Flags: nowait runasoriginaluser skipifnotsilent
Filename: "{app}\Elauncher.exe"; Check: AfterUpdate('show'); Flags: nowait runasoriginaluser skipifnotsilent
; interactive installs: offer to open it
Filename: "{app}\Elauncher.exe"; Description: "Open Elauncher"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM Elauncher.exe /F"; Flags: runhidden; RunOnceId: "StopLauncher"

[Code]
// Framework-dependent app: needs the .NET 10 Desktop Runtime (Microsoft.WindowsDesktop.App 10.x).
function DesktopRuntime10Present(): Boolean;
var
  Rec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Rec);
  if Result then FindClose(Rec);
end;

function AfterUpdate(Wanted: String): Boolean;
begin
  Result := CompareText(ExpandConstant('{param:ELAUNCHER|tray}'), Wanted) = 0;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not DesktopRuntime10Present() then
  begin
    if not WizardSilent() then
    begin
      if MsgBox('Elauncher needs the .NET 10 Desktop Runtime, which was not found on this PC.' + #13#10 + #13#10 +
                'Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this setup again.' + #13#10 + #13#10 +
                'Continue anyway?', mbConfirmation, MB_YESNO) = IDNO then
        Result := False;
    end;
  end;
end;
