# Amplithian Control installer, from the release zip. No admin needed.
#   .\Install.ps1              install or update, start with Windows (in the tray), start it now
#   .\Install.ps1 -NoStartup   do not start with Windows
#   .\Install.ps1 -Uninstall   stop it, remove it and its start-up entry (settings are kept)
param([switch]$NoStartup, [switch]$NoLaunch, [switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'Programs\AmplithianControl'
$exe = Join-Path $dest 'AmplithianControl.exe'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-From($name, $folder) {
    Get-Process $name -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path -like "$folder\*" } |
        ForEach-Object { $_.CloseMainWindow() | Out-Null; if (-not $_.WaitForExit(3000)) { $_.Kill(); $_.WaitForExit(5000) | Out-Null } }
}

Stop-From 'AmplithianControl' $dest
if ($Uninstall) {
    Remove-ItemProperty $run -Name AmplithianControl -ErrorAction SilentlyContinue
    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
    "Removed. Settings stay in $env:APPDATA\AmplithianControl."
    return
}

# Earlier versions were called ROG Control: replace that copy and its start-up entry.
$old = Join-Path $env:LOCALAPPDATA 'Programs\RogControl'
Stop-From 'RogControl' $old
Remove-ItemProperty $run -Name RogControl -ErrorAction SilentlyContinue
if (Test-Path $old) { Remove-Item -Recurse -Force $old }

New-Item -ItemType Directory -Force (Join-Path $dest 'tools') | Out-Null
Copy-Item -Force (Join-Path $here 'AmplithianControl.exe') $dest
Copy-Item -Force (Join-Path $here 'tools\*.ps1') (Join-Path $dest 'tools')
if ($NoStartup) { Remove-ItemProperty $run -Name AmplithianControl -ErrorAction SilentlyContinue }
else { Set-ItemProperty $run -Name AmplithianControl -Value "`"$exe`" --tray" }
"Installed to $dest"
if (-not $NoLaunch) { Start-Process $exe }
