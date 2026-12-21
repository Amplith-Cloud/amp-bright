# Publish ROG Control to %LOCALAPPDATA%\Programs\RogControl, register it to
# start with Windows (minimised to the tray), and start it. Run again to update.
# No admin needed.
param([switch]$NoStartup, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'Programs\RogControl'
$stage = Join-Path $repo 'publish'
$exe = Join-Path $dest 'RogControl.exe'

dotnet publish (Join-Path $repo 'src\RogControl\RogControl.csproj') -c Release -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Stop only an instance running from the install folder, so the files can be replaced.
Get-Process RogControl -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path -like "$dest\*" } |
    ForEach-Object { $_.CloseMainWindow() | Out-Null; if (-not $_.WaitForExit(3000)) { $_.Kill(); $_.WaitForExit(5000) | Out-Null } }

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item -Recurse -Force (Join-Path $stage '*') $dest

$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($NoStartup) { Remove-ItemProperty $run -Name RogControl -ErrorAction SilentlyContinue }
else { Set-ItemProperty $run -Name RogControl -Value "`"$exe`" --tray" }

"Installed to $dest"
if (-not $NoLaunch) { Start-Process $exe }
