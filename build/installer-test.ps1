# Installs Dilo quietly, opens it, installs again over the running copy (an update), closes it, and uninstalls.
# Fails on the first thing that isn't as it should be.
param([Parameter(Mandatory)] [string] $Setup)
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'Programs\Dilo'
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

Install
foreach ($f in 'Dilo.exe', 'wpfgfx_cor3.dll', 'sherpa-onnx-c-api.dll', 'onnxruntime.dll', 'silero_vad.onnx', 'NOTICES.txt') { if (-not (Test-Path (Join-Path $app $f))) { throw "$f wasn't installed" } }
if (-not (Get-ItemProperty $run -Name Dilo -ErrorAction SilentlyContinue)) { throw 'Start with Windows was not set' }
Write-Host "Installed to $app, with start-with-Windows"

Start-Process $exe -ArgumentList '--background'
Start-Sleep -Seconds 6
if ((Running) -ne 1) { throw "Dilo isn't running after opening it ($(Running) copies)" }
Start-Process $exe | Out-Null   # a second start shows the first one and leaves
Start-Sleep -Seconds 4
if ((Running) -ne 1) { throw "Opening Dilo again started a second copy" }
if (Test-Path (Join-Path $env:TEMP '.net\Dilo')) { throw 'Dilo unpacked files into Temp, where a clean up can delete them' }
Write-Host 'Dilo runs, once'

Install   # an update over the running copy: the installer closes it first
Start-Sleep -Seconds 2
Write-Host "Installed again over the running copy (Dilo running now: $(Running))"

# "Restart and update" in Dilo: the same arguments as Updater.RunInstaller. Dilo closes and its window opens again.
Start-Process $exe -ArgumentList '--background'
Start-Sleep -Seconds 5
$old = (Get-Process Dilo).Id
$p = Start-Process $Setup -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/REOPEN=window', "/LOG=$env:RUNNER_TEMP\dilo-setup.log" -PassThru
WaitFor $p 'The update'
$back = $null
for ($i = 0; $i -lt 40 -and -not $back; $i++) {
  Start-Sleep -Milliseconds 500
  $back = Get-Process Dilo -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $old -and $_.MainWindowTitle -eq 'Dilo by Noctera' }
}
if (-not $back) { throw "Dilo's window didn't open again after the update" }
Write-Host 'Restart and update: Dilo closed, updated and opened its window again'

WaitFor (Start-Process $exe -ArgumentList '--quit' -PassThru) '"Dilo.exe --quit"' 30
Start-Sleep -Seconds 3
if ((Running) -ne 0) { throw '"Dilo.exe --quit" did not close it' }
Write-Host '"Dilo.exe --quit" closed it'

$uninstaller = Join-Path $app 'unins000.exe'
$p = Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
WaitFor $p 'Uninstalling'
# The uninstaller hands over to a copy of itself, so give the files a moment to go.
for ($i = 0; $i -lt 60 -and (Test-Path $exe); $i++) { Start-Sleep -Milliseconds 500 }
Start-Sleep -Seconds 3
if (Get-ChildItem $app -Filter *.dll -ErrorAction SilentlyContinue) { throw 'DLLs are still there after uninstalling' }
if (Test-Path $exe) { throw 'Dilo.exe is still there after uninstalling' }
if (Get-ItemProperty $run -Name Dilo -ErrorAction SilentlyContinue) { throw 'The start-with-Windows entry is still there' }
Write-Host 'Uninstalled cleanly'
