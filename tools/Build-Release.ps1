# Builds the release zip: one self-contained AmplithianControl.exe (no .NET install needed),
# the installer, the Armoury Crate scripts and the licences. Output: dist\AmplithianControl-<version>-win-x64.zip
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$proj = Join-Path $repo 'src\AmplithianControl\AmplithianControl.csproj'
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$stage = Join-Path $repo "dist\AmplithianControl-$version-win-x64"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
dotnet publish $proj -c Release -r win-x64 --self-contained true -o "$stage\bin" --nologo `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
New-Item -ItemType Directory -Force "$stage\tools", "$stage\licenses" | Out-Null
Move-Item "$stage\bin\AmplithianControl.exe" $stage
Copy-Item "$repo\tools\*-ArmouryCrate.ps1" "$stage\tools"
Copy-Item "$repo\packaging\Install.ps1", "$repo\LICENSE", "$repo\README.md" $stage
Copy-Item "$repo\licenses\*" "$stage\licenses"
Remove-Item -Recurse -Force "$stage\bin"
$zip = "$stage.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$stage\*" -DestinationPath $zip
Get-Item $zip | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
(Get-FileHash $zip -Algorithm SHA256).Hash
