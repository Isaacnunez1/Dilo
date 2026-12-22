; Dilo installer (Inno Setup 6). Built by CI:
;   iscc /DAppVersion=0.1.N /DSourceDir=..\..\publish build\installer\Dilo.iss
; Installs for the person running it, in their own folder: no administrator rights, no Windows prompt.
; The voice engine is not inside: Dilo downloads the one the person picks, once, on first run.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\publish"
#endif

[Setup]
; Cancelling half way would leave Dilo closed and half copied.
AllowCancelDuringInstall=no
AppId={{B6E7D3A2-6C1F-4F0B-9A8E-2D5C7B41E9F3}
AppName=Dilo
AppVersion={#AppVersion}
AppVerName=Dilo by Noctera {#AppVersion}
AppPublisher=Noctera
AppPublisherURL=https://noctera.net/
AppUpdatesURL=https://noctera.net/
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Dilo by Noctera
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Dilo
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DefaultGroupName=Dilo
UninstallDisplayIcon={app}\Dilo.exe
UninstallDisplayName=Dilo by Noctera
OutputDir=..\..\installer-out
OutputBaseFilename=Dilo-Setup-{#AppVersion}
SetupIconFile=..\..\src\Dilo.App\Assets\Dilo.ico
WizardStyle=modern
WizardImageFile=wizard-164.bmp,wizard-410.bmp
WizardSmallImageFile=small-55.bmp,small-138.bmp
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel1=Dilo by Noctera
WelcomeLabel2=Hold Ctrl + Win, talk, and let go: your words are typed wherever you're writing.%n%nEverything runs on your PC. After installing, Dilo downloads its voice engine once.

[Tasks]
Name: "startup"; Description: "Start Dilo with Windows, in the tray (so the talk key always works)"
Name: "desktopicon"; Description: "Add a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\Dilo.exe"; DestDir: "{app}"; Flags: ignoreversion
; The window and voice engine parts, beside the app. Never packed inside Dilo.exe: those get unpacked to Temp, where any
; clean up can delete them while Dilo waits in the tray, and then its window can't open.
Source: "{#SourceDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\silero_vad.onnx"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\OFL-*.txt"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\third-party\NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Dilo"; Filename: "{app}\Dilo.exe"
Name: "{userdesktop}\Dilo"; Filename: "{app}\Dilo.exe"; Tasks: desktopicon

[Registry]
; The same entry Dilo's "Start with Windows" switch turns on and off. Removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Dilo"; \
  ValueData: """{app}\Dilo.exe"" --background"; Tasks: startup; Flags: uninsdeletevalue

[Run]
; Interactive install: open Dilo at the end. Quiet update from inside Dilo: open it again (its window, or only the tray).
Filename: "{app}\Dilo.exe"; Description: "Open Dilo"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Dilo.exe"; Parameters: "{code:ReopenArgs}"; Flags: nowait; Check: ShouldReopen

[Code]
function ShouldReopen(): Boolean;
begin
  Result := WizardSilent() and (ExpandConstant('{param:REOPEN|}') <> '');
end;

function ReopenArgs(Param: String): String;
begin
  if ExpandConstant('{param:REOPEN|}') = 'background' then Result := '--background' else Result := '';
end;

// Asks a running Dilo to close the proper way ("Dilo.exe --quit") before replacing or removing it.
procedure QuitRunningDilo();
var
  Code: Integer;
begin
  if FileExists(ExpandConstant('{app}\Dilo.exe')) then
    Exec(ExpandConstant('{app}\Dilo.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  QuitRunningDilo();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  QuitRunningDilo();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // The start-with-Windows entry may have been turned on later, from Dilo.
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Dilo');
    // Each person's voice, settings and transcript (AppData\Local\Noctera\Dilo) are kept, unless they say otherwise.
    // Never asked, and never deleted, on a quiet uninstall.
    if (not UninstallSilent()) and DirExists(ExpandConstant('{localappdata}\Noctera\Dilo')) then
      if MsgBox('Dilo is removed.' + #13#10 + #13#10 + 'Also delete your settings, your words, your transcript and the downloaded voice from this PC?' + #13#10 + #13#10 + 'Choose No to keep them for the next time you install Dilo.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ExpandConstant('{localappdata}\Noctera\Dilo'), True, True, True);
  end;
end;

