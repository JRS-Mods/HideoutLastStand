param(
    [string] $SPTPath = 'F:\SPT',
    [switch] $NoInstall
)

# Builds the client plugin, the server mod and the Fika link, packs dist\HideoutLastStand-<version>.zip, and installs them to the game.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$pluginName = 'HideoutSiege'
$serverName = 'HideoutSiege.Server'

if (-not (Test-Path (Join-Path $SPTPath 'BepInEx\core\BepInEx.dll'))) {
    throw "$SPTPath doesn't look like an SPT folder (no BepInEx\core\BepInEx.dll)."
}

$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $userDotnet } else { 'dotnet' }
$projects = @("client\$pluginName.csproj", "server\$serverName.csproj")
# The Fika link is built against Fika, never ships Fika itself, and is only loaded where Fika is installed.
$fikaLink = $null
if ((Test-Path (Join-Path $SPTPath 'BepInEx\plugins\Fika\Fika.Core.dll')) -or (Test-Path (Join-Path $SPTPath '_mods_disabled\BepInEx\plugins\Fika\Fika.Core.dll'))) {
    $projects += "fika\$pluginName.Fika.csproj"
    $fikaLink = Join-Path $root "fika\bin\Release\$pluginName.Fika.dll"
}
else { Write-Warning 'Fika.Core.dll not found: packing without the Fika link.' }
# The same for the AI layer: built against BigBrain (which SAIN needs), and only loaded where BigBrain is installed.
$brainsLink = $null
if ((Test-Path (Join-Path $SPTPath 'BepInEx\plugins\DrakiaXYZ-BigBrain.dll')) -or (Test-Path (Join-Path $SPTPath '_mods_disabled\BepInEx\plugins\DrakiaXYZ-BigBrain.dll'))) {
    $projects += "brains\$pluginName.Brains.csproj"
    $brainsLink = Join-Path $root "brains\bin\Release\$pluginName.Brains.dll"
}
else { Write-Warning 'DrakiaXYZ-BigBrain.dll not found: packing without the AI layer.' }
# A setting's name with a character BepInEx refuses (= \ " ' [ ] or a tab or newline) throws in the plugin's Awake, and
# everything after it (the patches, the rest of the settings) is never set up: caught here, before anything's built.
& python (Join-Path $root 'tools\checks\config_names.py') (Join-Path $root 'client') (Join-Path $root 'fika') (Join-Path $root 'dev')
if ($LASTEXITCODE -ne 0) { throw 'A setting has a name BepInEx refuses (see above).' }
foreach ($project in $projects) {
    & $dotnet build (Join-Path $root $project) -c Release "-p:SPTPath=$SPTPath" --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build of $project failed." }
}

$version = ([xml](Get-Content (Join-Path $root "client\$pluginName.csproj"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$clientDll = Join-Path $root "client\bin\Release\$pluginName.dll"
$serverDll = Join-Path $root "server\bin\Release\$serverName.dll"
$sounds = @(Get-ChildItem (Join-Path $root 'assets\sounds') -Filter '*.wav' -File)
if ($sounds.Count -eq 0) { throw 'No sounds in assets\sounds (tools\make_sounds.py makes them).' }
# The motion sensor's model stays in assets but isn't packed: sensors were taken out before 1.0.0.
$models = @(Get-ChildItem (Join-Path $root 'assets\models') -File | Where-Object { $_.Name -notlike 'sensor*' })
if ($models.Count -eq 0) { throw 'No charge model in assets\models (tools\charge\make_charge.ps1 makes it).' }

# The same layout zipped and installed.
$stage = Join-Path $root 'dist\stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$pluginStage = Join-Path $stage "BepInEx\plugins\$pluginName"
$serverStage = Join-Path $stage "SPT_Runtime\user\mods\$serverName"
New-Item -ItemType Directory -Force (Join-Path $pluginStage 'sounds'), (Join-Path $pluginStage 'models'), $serverStage | Out-Null
Copy-Item $clientDll, (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE.txt') $pluginStage
if ($fikaLink) { Copy-Item $fikaLink $pluginStage }
if ($brainsLink) { Copy-Item $brainsLink $pluginStage }
Copy-Item $sounds.FullName (Join-Path $pluginStage 'sounds')
Copy-Item $models.FullName (Join-Path $pluginStage 'models')
# The siege's area icons (tools\icons\make_icons.py makes them), next to the models. Without them the mod draws its own.
$icons = @(Get-ChildItem (Join-Path $root 'assets\icons') -Filter 'area_*.png' -File -ErrorAction SilentlyContinue)
if ($icons.Count -gt 0) {
    New-Item -ItemType Directory -Force (Join-Path $pluginStage 'icons') | Out-Null
    Copy-Item $icons.FullName (Join-Path $pluginStage 'icons')
}
# The words, a file for each language: English is built in too, and is the one a translation is made from.
& python (Join-Path $root 'tools\locales\check.py')
if ($LASTEXITCODE -ne 0) { throw 'The locale files and the code disagree (see above).' }
New-Item -ItemType Directory -Force (Join-Path $pluginStage 'locales'), (Join-Path $serverStage 'locales') | Out-Null
Copy-Item (Join-Path $root 'locales\client\*.json') (Join-Path $pluginStage 'locales')
Copy-Item (Join-Path $root 'locales\server\*.json') (Join-Path $serverStage 'locales')
# No rooms of the siege's own for Hideout Extensions to build any more (the new areas go into rooms you've built): an
# install from before that had them loses them.
$installedRooms = Join-Path $SPTPath "SPT_Runtime\user\mods\$serverName\hideoutextensions"
if (-not $NoInstall -and (Test-Path $installedRooms)) { Remove-Item $installedRooms -Recurse -Force }
# No asset bundles: the tablet looks like the Signal Jammer (server\SiegeTabletItem.cs), and nothing asks for the model in
# assets\bundles. Handed to the game anyway, every game downloads and keeps 2.8 MB it never uses.
# The tablet's film of the break-in and the picture of its case, where there are any, and how the siege's rooms are
# furnished (made with tools\rooms).
foreach ($extra in 'video', 'rooms') {
    $from = Join-Path $root "assets\$extra"
    if ((Test-Path $from) -and @(Get-ChildItem $from -File).Count -gt 0) {
        New-Item -ItemType Directory -Force (Join-Path $pluginStage $extra) | Out-Null
        Copy-Item (Join-Path $from '*') (Join-Path $pluginStage $extra)
    }
}
Copy-Item $serverDll, (Join-Path $root 'LICENSE.txt') $serverStage

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $root "dist\HideoutLastStand-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
Write-Host "Packed $zip"

if ($NoInstall) { return }
if (Get-Process -Name 'EscapeFromTarkov' -ErrorAction SilentlyContinue) { throw 'The game is running: close it before installing, or use -NoInstall.' }
if (Get-Process -Name 'SPT.Server' -ErrorAction SilentlyContinue) { throw 'The SPT server is running: close it before installing, or use -NoInstall.' }
# The tablet's model, from a build that still handed it out.
$installedServer = Join-Path $SPTPath "SPT_Runtime\user\mods\$serverName"
foreach ($stale in 'bundles', 'bundles.json') {
    $path = Join-Path $installedServer $stale
    if (Test-Path $path) { Remove-Item $path -Recurse -Force; Write-Host "Removed the unused $stale from the installed server mod." }
}
# The old shutter's curtain, from before the rolling one (tools\shutter).
$oldShutter = Join-Path $SPTPath "BepInEx\plugins\$pluginName\models\shutter_door.mesh"
if (Test-Path $oldShutter) { Remove-Item $oldShutter }
Copy-Item (Join-Path $stage '*') $SPTPath -Recurse -Force
Write-Host "Installed to $SPTPath"
