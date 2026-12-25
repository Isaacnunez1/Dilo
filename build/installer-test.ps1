# First moves a PC over from the last Dilo that was installed for one account (v0.1.58, in AppData) the way its own
# "Restart and update" would. Then installs Dilo quietly (to Program Files, with the task that opens it with
# administrator rights), opens it, installs again over the running copy (an update), closes it, and uninstalls.
# Fails on the first thing that isn't as it should be.
param([Parameter(Mandatory)] [string] $Setup, [switch] $Inner)
$ErrorActionPreference = 'Stop'

# The test itself runs in a second PowerShell, watched from here. If it stops moving, this says where it was and what
# was running, and fails: a hang never holds the build. (It did, several times, with the build's log lost each time.)
# The test's output goes to a file, and whatever it started and left behind is ended here: a program left running that
# was handed this step's output keeps the step from ever finishing.
if (-not $Inner) {
  $Setup = (Resolve-Path $Setup).Path
  $out = Join-Path $env:RUNNER_TEMP 'installer-test.log'
  $err = Join-Path $env:RUNNER_TEMP 'installer-test.err.log'
  Remove-Item $out, $err -ErrorAction SilentlyContinue
  $began = Get-Date
  $session = (Get-Process -Id $PID).SessionId

  # How far it got is also kept on a branch (ci-progress) as it goes, so it can be read even if this machine stops answering.
  $notes = [System.Collections.Generic.List[string]]::new()
  $kept = Join-Path $env:RUNNER_TEMP 'ci-progress'
  $lastKept = [DateTime]::MinValue
  # The token stays here: nothing the test starts gets it, and it is never written out.
  $token = $env:GH_TOKEN
  $env:GH_TOKEN = $null
  function Keep([switch] $now) {
    if (-not $token -or -not $env:GITHUB_REPOSITORY) { return }
    if (-not $now -and ((Get-Date) - $script:lastKept).TotalSeconds -lt 20) { return }
    $script:lastKept = Get-Date
    try {
      if (-not (Test-Path $kept)) {
        New-Item -ItemType Directory $kept | Out-Null
        & git -C $kept init -q -b ci-progress 2>&1 | Out-Null
        & git -C $kept config user.name 'github-actions' 2>&1 | Out-Null
        & git -C $kept config user.email 'github-actions@users.noreply.github.com' 2>&1 | Out-Null
      }
      @("Installer test of $env:GITHUB_SHA (build $env:VERSION), kept at $((Get-Date).ToUniversalTime().ToString('HH:mm:ss')) UTC") + $notes | Set-Content (Join-Path $kept 'installer-test.txt')
      & git -C $kept add -A 2>&1 | Out-Null
      & git -C $kept commit -q --amend --allow-empty -m "Installer test progress" 2>&1 | Out-Null
      if ($LASTEXITCODE -ne 0) { & git -C $kept commit -q --allow-empty -m "Installer test progress" 2>&1 | Out-Null }
      & git -C $kept push -q -f "https://x-access-token:$token@github.com/$($env:GITHUB_REPOSITORY).git" ci-progress 2>&1 | Out-Null
    } catch { }
  }
  function Say([string] $line) {
    if ($token) { $line = $line.Replace($token, '***') }
    Write-Host $line
    $notes.Add($line)
  }

  $test = Start-Process pwsh -ArgumentList '-NoProfile', '-NonInteractive', '-File', "`"$PSCommandPath`"", '-Setup', "`"$Setup`"", '-Inner' `
    -PassThru -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err
  $null = $test.Handle
  $shown = 0
  function ShowNew() {
    $lines = @(Get-Content $out -ErrorAction SilentlyContinue)
    if ($lines.Count -gt $script:shown) { $lines[$script:shown..($lines.Count - 1)] | ForEach-Object { Say $_ }; $script:shown = $lines.Count; Keep }
  }
  # Everything started since the test began, in this session, that is still running.
  function Started() {
    Get-CimInstance Win32_Process -ErrorAction SilentlyContinue |
      Where-Object { $_.ProcessId -ne $PID -and $_.SessionId -eq $session -and $_.CreationDate -ge $began }
  }
  Keep -now
  $limit = (Get-Date).AddMinutes(8)
  while (-not $test.HasExited -and (Get-Date) -lt $limit) { Start-Sleep -Seconds 2; ShowNew }
  ShowNew
  $stuck = -not $test.HasExited
  if ($stuck) {
    Say 'FAILED: the installer test was still going after 8 minutes. The end of the installer log:'
    Get-Content "$env:RUNNER_TEMP\dilo-setup.log" -Tail 40 -ErrorAction SilentlyContinue | ForEach-Object { Say "  $_" }
    & taskkill.exe /PID $test.Id /T /F 2>&1 | Out-Null
    Start-Sleep -Seconds 2
    ShowNew
  }
  Get-Content $err -ErrorAction SilentlyContinue | ForEach-Object { Say $_ }
  # What the test left running. Dilo, its installer and anything else running from this account's folders are ended,
  # and so are the kinds of Windows' own programs that get handed a program's output (the crash reporter, a command window).
  $mine = @($env:LOCALAPPDATA, $env:TEMP, $env:RUNNER_TEMP, (Join-Path $env:ProgramFiles 'Dilo by Noctera'), (Split-Path $Setup)) | Where-Object { $_ }
  $left = @(Started)
  if ($left.Count -gt 0) { Say 'Still running, started during the test:' }
  foreach ($p in $left) {
    $path = "$($p.ExecutablePath)"
    $ours = $p.Name -match '^(Dilo|unins|_iu|WerFault|schtasks|cmd|powershell|pwsh|curl|conhost)' -or $p.Name -like '*.tmp' `
      -or ($path -and @($mine | Where-Object { $path.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0)
    Say "  $($p.ProcessId) (from $($p.ParentProcessId)) $($p.Name)$(if ($ours) { ': ended' } else { ': left alone' })  $($p.CommandLine)"
    if ($ours) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
  }
  $code = if ($stuck) { 1 } else { $test.ExitCode }
  Say "The installer test ended with $code after $([int]((Get-Date) - $began).TotalSeconds) seconds"
  Keep -now
  exit $code
}
$app = Join-Path $env:ProgramFiles 'Dilo by Noctera'
$oldApp = Join-Path $env:LOCALAPPDATA 'Programs\Dilo'
$task = '\Noctera\Dilo'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Dilo.lnk'
$exe = Join-Path $app 'Dilo.exe'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$env:DILO_HOME = Join-Path $env:RUNNER_TEMP 'dilo-install-home'

# Every wait has a limit, so a stuck step fails by name instead of holding up the build. (Start-Process -Wait has none,
# and also waits for anything the program started.)
function WaitFor($process, [string] $what, [int] $seconds = 90) {
  $null = $process.Handle   # keeps the exit code readable
  if (-not $process.WaitForExit($seconds * 1000)) {
    Get-Content "$env:RUNNER_TEMP\dilo-setup.log" -Tail 30 -ErrorAction SilentlyContinue
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    throw "$what was still running after $seconds seconds"
  }
}
function Install() {
  $p = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=startup', "/LOG=$env:RUNNER_TEMP\dilo-setup.log" -PassThru
  WaitFor $p 'Setup'
  if ($p.ExitCode -ne 0) { Get-Content "$env:RUNNER_TEMP\dilo-setup.log" -Tail 30; throw "Setup exited with $($p.ExitCode)" }
}
function Running() { @(Get-Process Dilo -ErrorAction SilentlyContinue).Count }
function WindowOfANewDilo($old) {
  for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 500
    $back = Get-Process Dilo -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $old -and $_.MainWindowTitle -eq 'Dilo by Noctera' }
    if ($back) { return $back }
  }
}

function Step([string] $what) { Write-Host "[$(Get-Date -Format HH:mm:ss)] $what" }
function QuitDilo() {
  WaitFor (Start-Process $exe -ArgumentList '--quit' -PassThru) '"Dilo.exe --quit"' 30
  for ($i = 0; $i -lt 30 -and (Running) -ne 0; $i++) { Start-Sleep -Milliseconds 500 }
  if ((Running) -ne 0) { throw '"Dilo.exe --quit" did not close it' }
}

$failed = $false
try {
# ---- Moving over from the copy in AppData ----
Step 'Downloading Dilo 0.1.58'
$oldSetup = Join-Path $env:RUNNER_TEMP 'Dilo-Setup-0.1.58.exe'
# curl, because its time limit covers the whole download: Invoke-WebRequest's only covers getting an answer, and a
# download that stalls half way then waits for ever.
for ($try = 1; $try -le 3 -and -not (Test-Path $oldSetup); $try++) {
  & curl.exe --location --fail --silent --show-error --connect-timeout 20 --max-time 100 --output $oldSetup 'https://github.com/Isaacnunez1/Dilo/releases/download/v0.1.58/Dilo-Setup-0.1.58.exe'
  if ($LASTEXITCODE -ne 0) { Step "The download failed (curl said $LASTEXITCODE)"; Remove-Item $oldSetup -ErrorAction SilentlyContinue; Start-Sleep -Seconds (5 * $try) }
}
if (-not (Test-Path $oldSetup)) { throw "Couldn't download Dilo 0.1.58 to test moving over from it" }
Step 'Installing Dilo 0.1.58, for this account'
$p = Start-Process $oldSetup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=startup,desktopicon' -PassThru
WaitFor $p 'Setup of 0.1.58'
$oldExe = Join-Path $oldApp 'Dilo.exe'
if (-not (Test-Path $oldExe)) { throw 'Dilo 0.1.58 did not install to AppData' }
if (-not (Test-Path $desktop)) { throw 'Dilo 0.1.58 did not make its desktop shortcut' }
Start-Process $oldExe -ArgumentList '--background'
Start-Sleep -Seconds 6
if ((Running) -ne 1) { throw "Dilo 0.1.58 isn't running ($(Running) copies)" }
$old = (Get-Process Dilo).Id
# The arguments 0.1.58's own "Restart and update" gives the installer.
Step 'Installing this Dilo over it'
$p = Start-Process $Setup -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/REOPEN=window', '/MERGETASKS=!startup,!desktopicon', "/LOG=$env:RUNNER_TEMP\dilo-setup.log" -PassThru
WaitFor $p 'Moving over from 0.1.58' 180
if ($p.ExitCode -ne 0) { Get-Content "$env:RUNNER_TEMP\dilo-setup.log" -Tail 40; throw "Setup over 0.1.58 exited with $($p.ExitCode)" }
Step "Setup is done. Dilo running now: $(Running)"
if (Test-Path $oldExe) { throw 'The old copy in AppData is still there' }
if (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6E7D3A2-6C1F-4F0B-9A8E-2D5C7B41E9F3}_is1') { throw 'The old copy is still listed in Installed apps' }
if (-not (Test-Path $exe)) { throw 'The new Dilo is not in Program Files' }
$starts = (Get-ItemProperty $run -Name Dilo -ErrorAction SilentlyContinue).Dilo
if ($starts -ne "`"$exe`" --background") { throw "Start with Windows was not kept, pointing at the new place: $starts" }
if (-not (Test-Path $desktop)) { throw 'The desktop shortcut was not kept' }
$target = (New-Object -ComObject WScript.Shell).CreateShortcut($desktop).TargetPath
if ($target -ne $exe) { throw "The desktop shortcut points at $target" }
& schtasks.exe /Query /TN $task | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The task that opens Dilo with administrator rights was not registered' }
$back = WindowOfANewDilo $old
if (-not $back) { throw "Dilo's window didn't open again after moving over" }
if ($back.Path -ne $exe) { throw "The Dilo that opened is $($back.Path)" }
if ((Running) -ne 1) { throw "After moving over: $(Running) copies of Dilo are running" }
Write-Host 'Moved over from 0.1.58 in AppData: old copy gone, new one in Program Files and open, start-with-Windows and the desktop shortcut kept'
QuitDilo

# ---- Installing, updating, uninstalling ----
Step 'Installing'
Install
foreach ($f in 'Dilo.exe', 'wpfgfx_cor3.dll', 'sherpa-onnx-c-api.dll', 'onnxruntime.dll', 'silero_vad.onnx', 'NOTICES.txt') { if (-not (Test-Path (Join-Path $app $f))) { throw "$f wasn't installed" } }
if (-not (Get-ItemProperty $run -Name Dilo -ErrorAction SilentlyContinue)) { throw 'Start with Windows was not set' }
& schtasks.exe /Query /TN $task | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The task that opens Dilo with administrator rights was not registered' }
Write-Host "Installed to $app, with start-with-Windows and the administrator task"

Step 'Opening Dilo'
Start-Process $exe -ArgumentList '--background'
Start-Sleep -Seconds 6
if ((Running) -ne 1) { throw "Dilo isn't running after opening it ($(Running) copies)" }
Start-Process $exe | Out-Null   # a second start shows the first one and leaves
Start-Sleep -Seconds 4
if ((Running) -ne 1) { throw "Opening Dilo again started a second copy" }
# Through the task, as the Start menu and sign-in do: still one Dilo.
Step 'Opening it through the task'
& schtasks.exe /Run /TN $task | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The administrator task did not start' }
Start-Sleep -Seconds 5
if ((Running) -ne 1) { throw "After the task: $(Running) copies of Dilo are running" }
if (Test-Path (Join-Path $env:TEMP '.net\Dilo')) { throw 'Dilo unpacked files into Temp, where a clean up can delete them' }
Write-Host 'Dilo runs, once'

Step 'Installing over the running copy'
Install   # an update over the running copy: the installer closes it first
Start-Sleep -Seconds 2
Write-Host "Installed again over the running copy (Dilo running now: $(Running))"

# "Restart and update" in Dilo: the same arguments as Updater.RunInstaller. Dilo closes and its window opens again.
Step 'Restart and update'
Start-Process $exe -ArgumentList '--background'
Start-Sleep -Seconds 5
$old = (Get-Process Dilo).Id
$p = Start-Process $Setup -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/REOPEN=window', "/LOG=$env:RUNNER_TEMP\dilo-setup.log" -PassThru
WaitFor $p 'The update'
if (-not (WindowOfANewDilo $old)) { throw "Dilo's window didn't open again after the update" }
Write-Host 'Restart and update: Dilo closed, updated and opened its window again'

QuitDilo
Write-Host '"Dilo.exe --quit" closed it'
Step 'Uninstalling'

$uninstaller = Join-Path $app 'unins000.exe'
$p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
WaitFor $p 'Uninstalling'
# The uninstaller hands over to a copy of itself, so give the files a moment to go.
for ($i = 0; $i -lt 60 -and (Test-Path $exe); $i++) { Start-Sleep -Milliseconds 500 }
Start-Sleep -Seconds 3
if (Get-ChildItem $app -Filter *.dll -ErrorAction SilentlyContinue) { throw 'DLLs are still there after uninstalling' }
if (Test-Path $exe) { throw 'Dilo.exe is still there after uninstalling' }
if (Get-ItemProperty $run -Name Dilo -ErrorAction SilentlyContinue) { throw 'The start-with-Windows entry is still there' }
if (Test-Path $desktop) { throw 'The desktop shortcut is still there' }
& schtasks.exe /Query /TN $task 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { throw 'Uninstalling left the administrator task' }
Write-Host 'Uninstalled cleanly'
}
catch {
  $failed = $true
  Write-Host "FAILED: $_"
  Write-Host $_.ScriptStackTrace
  Write-Host "Dilo running: $(Running)"
  Get-Content "$env:RUNNER_TEMP\dilo-setup.log" -Tail 40 -ErrorAction SilentlyContinue
}
finally {
  # Anything this test started and left running would hold the build step open for ever (it has the step's output).
  Get-Process Dilo, 'Dilo-Setup-*', 'unins000', '_iu*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
# A check above expects schtasks to fail, which would otherwise be this script's exit code.
if ($failed) { exit 1 }
exit 0
