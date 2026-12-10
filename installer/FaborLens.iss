; Inno Setup script for Fabor Lens. Build it with scripts\build-release.ps1, which
; publishes the app into dist\publish first and passes the version in.
;
; Installs for the current user only, so it never asks for administrator rights.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "Fabor Lens"
#define AppExe "FaborLens.exe"
; Must match the value name the app itself uses for "Start with Windows" (Hotkeys.cs).
#define RunValue "FaborLens"

[Setup]
; Never change AppId: it is how an update finds the earlier install.
AppId={{B7E4D2A9-3F61-4E8C-A5D0-91C27F6B3E48}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\dist
OutputBaseFilename=FaborLens-Setup-{#AppVersion}
SetupIconFile=..\src\FaborLens\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The app holds this mutex while running, so Setup asks for it to be closed before updating.
AppMutex=FaborLens.SingleInstance
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start {#AppName} when I sign in to Windows"; Flags: unchecked

[Files]
Source: "..\dist\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExe}"" --minimized"; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { "Start with Windows" can also be switched on inside the app, so always remove it. }
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#RunValue}');

    { Settings, encrypted API keys and remembered translations live outside the install folder. }
    DataDir := ExpandConstant('{localappdata}\FaborLens');
    if DirExists(DataDir) and not UninstallSilent then
    begin
      if MsgBox('Also remove your settings, saved API keys and remembered translations?',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
