# Remakes assets\tablet\frame.png, the tablet's case as the mod draws it, from the model in assets: Blender renders it
# face on, then the screen's cut out of the picture.
param(
    [string]$Blender = 'C:\Program Files\Blender Foundation\Blender 5.2\blender.exe',
    [string]$Python = 'python',
    [int]$Width = 1400
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $root 'dist\tablet_work'
$out = Join-Path $root 'assets\tablet'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work, $out | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $root 'assets\rugged tablet 3d model.zip'), $work)
$model = Join-Path $work 'rugged_tablet_3d_model.fbx'
$whole = Join-Path $work 'whole.png'
# The side with the screen is the one seen from -Y.
& $Blender -b --factory-startup --python (Join-Path $PSScriptRoot 'render.py') -- $model $whole -1 none $Width | Select-String 'RENDERED|Traceback|Error:'
if (-not (Test-Path $whole)) { throw 'Blender failed.' }
& $Python (Join-Path $PSScriptRoot 'frame.py') $whole (Join-Path $out 'frame.png')
if ($LASTEXITCODE -ne 0) { throw 'Cutting the screen out failed.' }
Get-ChildItem $out | ForEach-Object { "$($_.Name): $([math]::Round($_.Length / 1KB)) KB" }
