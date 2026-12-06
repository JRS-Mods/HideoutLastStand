# Makes the rolling shutter's model and clip in assets\models from rolling_shutter_door.blend (see export_shutter.py).
# The mod reads them directly. build_door_shutter.py makes the .blend itself, if it ever needs making again:
#   blender -b --factory-startup --python build_door_shutter.py -- tools\shutter
param(
    [string]$Blender = 'C:\Program Files\Blender Foundation\Blender 5.2\blender.exe'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$out = Join-Path $root 'assets\models'
& $Blender -b (Join-Path $PSScriptRoot 'rolling_shutter_door.blend') --python (Join-Path $PSScriptRoot 'export_shutter.py') -- $out | Select-String 'SHUTTER|Traceback|Error'
if ($LASTEXITCODE -ne 0) { throw 'Blender failed.' }
# The old shutter's curtain, from before the rolling one.
$old = Join-Path $out 'shutter_door.mesh'
if (Test-Path $old) { Remove-Item $old }
Get-ChildItem $out -Filter 'shutter_*' | ForEach-Object { "$($_.Name): $([math]::Round($_.Length / 1KB)) KB" }
