<#
.SYNOPSIS
  Puts Armoury Crate's services and scheduled tasks back as Disable-ArmouryCrate.ps1 found them. Run elevated.
#>
$ErrorActionPreference = 'Stop'
$state = 'C:\ProgramData\AmplithianControl\armoury-crate-before.json'
$oldState = 'C:\ProgramData\RogControl\armoury-crate-before.json'  # saved under the app's earlier name
if (-not (Test-Path $state) -and (Test-Path $oldState)) { New-Item -ItemType Directory -Force (Split-Path $state) | Out-Null; Copy-Item $oldState $state }
if (-not (Test-Path $state)) { throw "No saved state at $state" }
$before = Get-Content -Raw $state | ConvertFrom-Json
foreach ($s in $before.services) {
  try {
    Set-Service -Name $s.name -StartupType $s.start
    if ($s.status -eq 'Running') { Start-Service -Name $s.name -ErrorAction SilentlyContinue }
    Write-Host "service restored: $($s.name) ($($s.start))"
  } catch { Write-Warning "service $($s.name): $($_.Exception.Message)" }
}
foreach ($t in $before.tasks) {
  if ($t.state -ne 'Disabled') {
    try { Enable-ScheduledTask -TaskPath $t.path -TaskName $t.name | Out-Null; Write-Host "task enabled: $($t.path)$($t.name)" }
    catch { Write-Warning "task $($t.name): $($_.Exception.Message)" }
  }
}
Write-Host "Restored. Armoury Crate's app starts again at the next sign-in. $state is kept; delete it before disabling again if you want a fresh snapshot."
