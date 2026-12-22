; Dilo installer (Inno Setup 6). Built by CI:
;   iscc /DAppVersion=0.1.N /DSourceDir=..\..\publish build\installer\Dilo.iss
; Asks Windows for administrator rights once, here, and installs to Program Files. It then registers a task that
; opens Dilo with administrator rights, so Dilo itself never has to ask and its keys, typing and clicks also work in
; apps that run as administrator (see Platform\Elevation.cs). Each person's own things stay in AppData\Local\Noctera\Dilo.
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
PrivilegesRequired=admin
; Shortcuts and the start-with-Windows entry are for the account installing it, which is who uses Dilo.
UsedUserAreasWarning=no
DefaultDirName={autopf}\Dilo by Noctera
; Always Program Files, also over a copy from before Dilo ran with administrator rights (that one is removed below).
UsePreviousAppDir=no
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
WelcomeLabel2=Hold Ctrl + Win, talk, and let go: your words are typed wherever you're writing.%n%nEverything runs on your PC. After installing, Dilo downloads its voice engine once.%n%nWindows asks once, now, for permission. After that Dilo never asks again, and its keys work in every app.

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

[UninstallDelete]
; A desktop shortcut put back when moving over from the copy in AppData (see KeepWhatWasThere).
Type: files; Name: "{userdesktop}\Dilo.lnk"

[Run]
; The task that opens Dilo with administrator rights, without Windows asking each time.
Filename: "{app}\Dilo.exe"; Parameters: "--register-elevation"; Flags: runhidden waituntilterminated
; Interactive install: open Dilo at the end. Quiet update from inside Dilo: open it again (its window, or only the tray).
Filename: "{app}\Dilo.exe"; Description: "Open Dilo"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Dilo.exe"; Parameters: "{code:ReopenArgs}"; Flags: nowait; Check: ShouldReopen

[UninstallRun]
Filename: "{app}\Dilo.exe"; Parameters: "--unregister-elevation"; Flags: runhidden waituntilterminated; RunOnceId: "DiloTask"

[Code]
var
  HadStartup, HadDesktopIcon: Boolean;

function ShouldReopen(): Boolean;
begin
  Result := WizardSilent() and (ExpandConstant('{param:REOPEN|}') <> '');
end;

function ReopenArgs(Param: String): String;
begin
  if ExpandConstant('{param:REOPEN|}') = 'background' then Result := '--background' else Result := '';
end;

// Asks a running Dilo to close the proper way ("Dilo.exe --quit") before replacing or removing it.
procedure QuitRunningDilo(Exe: String);
var
  Code: Integer;
begin
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// Before Dilo ran with administrator rights it was installed for one account, under AppData\Local\Programs.
// That copy is closed and removed quietly (its uninstaller keeps the person's settings, words and voice), so only the
// new one is left.
procedure RemoveOldPerUserCopy();
var
  Dir: String;
  Code, I: Integer;
begin
  Dir := ExpandConstant('{localappdata}\Programs\Dilo');
  if not FileExists(Dir + '\unins000.exe') then exit;
  QuitRunningDilo(Dir + '\Dilo.exe');
  Exec(Dir + '\unins000.exe', '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);
  // The uninstaller hands over to a copy of itself: give the files a moment to go.
  for I := 1 to 40 do
  begin
    if not FileExists(Dir + '\Dilo.exe') then break;
    Sleep(250);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // Removing the old copy also removes its start-with-Windows entry and desktop shortcut: they are put back after.
  HadStartup := RegValueExists(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Dilo');
  HadDesktopIcon := FileExists(ExpandConstant('{userdesktop}\Dilo.lnk'));
  QuitRunningDilo(ExpandConstant('{app}\Dilo.exe'));
  RemoveOldPerUserCopy();
  Result := '';
end;

// Start with Windows and the desktop shortcut stay as the person had them, pointing at the new place.
procedure KeepWhatWasThere();
var
  Exe: String;
begin
  Exe := ExpandConstant('{app}\Dilo.exe');
  if HadStartup then
    RegWriteStringValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Dilo', '"' + Exe + '" --background');
  if HadDesktopIcon and not FileExists(ExpandConstant('{userdesktop}\Dilo.lnk')) then
    CreateShellLink(ExpandConstant('{userdesktop}\Dilo.lnk'), 'Dilo by Noctera', Exe, '', ExpandConstant('{app}'), '', 0, SW_SHOWNORMAL);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then KeepWhatWasThere();
end;

function InitializeUninstall(): Boolean;
begin
  QuitRunningDilo(ExpandConstant('{app}\Dilo.exe'));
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

