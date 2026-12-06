# Remakes the security tablet's asset bundle (assets\bundles\...) from the model in assets, with Unity. Unity has to be
# the game's version and licensed: have Unity Hub open and signed in while this runs.
param(
    [string]$Unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.43f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $root 'dist\tablet_unity'
$log = Join-Path $root 'dist\tablet_unity.log'
if (-not (Test-Path (Join-Path $project 'ProjectSettings'))) {
    $making = Start-Process $Unity -ArgumentList '-batchmode', '-nographics', '-quit', '-createProject', "`"$project`"", '-logFile', "`"$log`"" -Wait -PassThru
    if ($making.ExitCode -ne 0) { Get-Content $log -Tail 15; throw 'Unity could not make the project (is Unity Hub open and signed in?).' }
}
$tablet = Join-Path $project 'Assets\Tablet'
if (Test-Path $tablet) { Remove-Item $tablet -Recurse -Force }
New-Item -ItemType Directory -Force $tablet, (Join-Path $project 'Assets\Editor') | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $root 'assets\rugged tablet 3d model.zip'), $tablet)
Copy-Item (Join-Path $PSScriptRoot 'BuildTablet.cs') (Join-Path $project 'Assets\Editor') -Force
$bundles = Join-Path $project 'Bundles'
if (Test-Path $bundles) { Remove-Item $bundles -Recurse -Force }
$building = Start-Process $Unity -ArgumentList '-batchmode', '-nographics', '-quit', '-projectPath', "`"$project`"", '-executeMethod', 'BuildTablet.Build', '-logFile', "`"$log`"" -Wait -PassThru
Get-Content $log | Select-String '^TABLET'
$key = 'assets\hideoutsiege\item_spec_tablet.bundle'
$built = Join-Path $bundles $key
if ($building.ExitCode -ne 0 -or -not (Test-Path $built)) { Get-Content $log | Select-String 'error|Exception' | Select-Object -First 15; throw 'Unity did not build the bundle.' }
$out = Join-Path $root "assets\bundles\$key"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
Copy-Item $built $out -Force
"$key`: $([math]::Round((Get-Item $out).Length / 1KB)) KB"
