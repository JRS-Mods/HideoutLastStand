param(
    [Parameter(Mandatory = $true)][string]$Name,
    [switch]$Second,
    [switch]$Show
)
# Starts the game logged in as one of this PC's server's profiles, by its login name (e.g. buildone), with no test driver
# or test settings: F:\SPT, or with -Second the second copy (F:\SPT_CoopTest, made by make_second_copy.ps1) so two
# players can be on one PC. Start the server first. -Show only prints what it would run.
#   powershell -ExecutionPolicy Bypass -File dev\play.ps1 buildone
#   powershell -ExecutionPolicy Bypass -File dev\play.ps1 buildtwo -Second
$ErrorActionPreference = 'Stop'
$profiles = 'F:\SPT\SPT_Runtime\user\profiles'
$id = $null
foreach ($file in Get-ChildItem -LiteralPath $profiles -Filter '*.json') {
    # The login name is near the start of the file: no need to read the whole profile.
    $reader = New-Object System.IO.StreamReader($file.FullName)
    $buffer = New-Object char[] 4096
    $head = New-Object string($buffer, 0, $reader.Read($buffer, 0, 4096))
    $reader.Close()
    if ($head -match ('"username"\s*:\s*"' + [regex]::Escape($Name.ToLower()) + '"') -and $head -match '"id"\s*:\s*"([0-9a-f]{24})"') {
        $id = $Matches[1]
        break
    }
}
if (-not $id) { throw "No profile called '$Name' in $profiles." }
$dir = if ($Second) { 'F:\SPT_CoopTest' } else { 'F:\SPT' }
$exe = Join-Path $dir 'EscapeFromTarkov.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "No game at $exe (for -Second, run dev\make_second_copy.ps1 first)." }
$cfg = '{\"BackendUrl\":\"https://127.0.0.1:6969\",\"Version\":\"live\",\"MatchingVersion\":\"live\"}'
$arguments = "-token=$id -config=$cfg"
if ($Show) { Write-Host "$exe $arguments"; return }
Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList $arguments
Write-Host "Started $Name ($id) in $dir."
