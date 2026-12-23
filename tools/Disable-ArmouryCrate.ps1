<#
.SYNOPSIS
  Stops and disables Armoury Crate and the ASUS background services that fight Amplithian Control.
  Saves each service's and task's prior state first; Restore-ArmouryCrate.ps1 puts them back.
  Run elevated.

  Kept running on purpose:
    ASUSOptimization  - Fn hotkeys (brightness, mute, etc.) until Amplithian Control handles them itself
    AsusPTPService    - the precision touchpad
    the ATK ACPI driver (ASUS System Control Interface) - Amplithian Control talks to it
#>
$ErrorActionPreference = 'Stop'
$state = 'C:\ProgramData\AmplithianControl\armoury-crate-before.json'
$oldState = 'C:\ProgramData\RogControl\armoury-crate-before.json'  # saved under the app's earlier name
if (-not (Test-Path $state) -and (Test-Path $oldState)) { New-Item -ItemType Directory -Force (Split-Path $state) | Out-Null; Copy-Item $oldState $state }

$services = 'ArmouryCrateService', 'ArmouryCrateControlInterface', 'LightingService', 'Aura Wallpaper Service',
  'ROG Live Service', 'AsusAppService', 'AsusCertService', 'ASUSSoftwareManager', 'ASUSSwitch',
  'ASUSSystemAnalysis', 'ASUSSystemDiagnosis'
$tasks = Get-ScheduledTask -TaskPath '\ASUS\' -ErrorAction SilentlyContinue
$procs = 'ArmouryCrate', 'ArmouryCrate.UserSessionHelper', 'ArmourySwAgent', 'ArmourySocketServer', 'AcPowerNotification',
  'LightingService', 'AuraWallpaperService', 'ROGLiveService', 'P508PowerAgent'

New-Item -ItemType Directory -Force (Split-Path $state) | Out-Null
if (Test-Path $state) {
  Write-Host "Prior state already saved at $state (kept; a second run does not overwrite it)"
} else {
  $before = [ordered]@{
    saved    = (Get-Date).ToString('s')
    services = @($services | ForEach-Object { Get-Service -Name $_ -ErrorAction SilentlyContinue } |
                 ForEach-Object { [ordered]@{ name = $_.Name; start = "$($_.StartType)"; status = "$($_.Status)" } })
    tasks    = @($tasks | ForEach-Object { [ordered]@{ path = $_.TaskPath; name = $_.TaskName; state = "$($_.State)" } })
  }
  $before | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 $state
  Write-Host "Prior state saved to $state"
}

foreach ($t in $tasks) {
  try { Stop-ScheduledTask -InputObject $t -ErrorAction SilentlyContinue; Disable-ScheduledTask -InputObject $t | Out-Null; Write-Host "task disabled: $($t.TaskPath)$($t.TaskName)" }
  catch { Write-Warning "task $($t.TaskName): $($_.Exception.Message)" }
}
foreach ($n in $services) {
  $s = Get-Service -Name $n -ErrorAction SilentlyContinue
  if (-not $s) { Write-Host "service not present: $n"; continue }
  try { Set-Service -Name $n -StartupType Disabled; Stop-Service -Name $n -Force -NoWait -ErrorAction SilentlyContinue; Write-Host "service disabled: $n" }
  catch { Write-Warning "service ${n}: $($_.Exception.Message)" }
}
Start-Sleep -Seconds 3
Get-Process -Name $procs -ErrorAction SilentlyContinue | ForEach-Object { try { $_ | Stop-Process -Force; Write-Host "stopped: $($_.ProcessName)" } catch {} }
Get-Service -Name $services -ErrorAction SilentlyContinue | Format-Table Name, StartType, Status -AutoSize | Out-Host
