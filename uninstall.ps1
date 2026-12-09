# Removes Spire VR Diorama from Slay the Spire 2. Your saves are not touched.
param([string]$GameDir = "")
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "find-game.ps1")
if (-not $GameDir) { $GameDir = Find-GameDir }
if (-not $GameDir) { throw "Could not find Slay the Spire 2 in your Steam libraries. Run again with -GameDir `"<your game folder>`"." }
$modDir = Join-Path $GameDir "mods\StsVr"
$cfg = Join-Path $GameDir "override.cfg"
if (Test-Path $modDir) { Remove-Item -Recurse -Force $modDir; Write-Host "Removed $modDir" }
if ((Test-Path $cfg) -and (Select-String -Path $cfg -Pattern "Spire VR Diorama" -Quiet)) {
    Remove-Item -Force $cfg; Write-Host "Removed $cfg"
}
Write-Host "Done. The game will start normally."
