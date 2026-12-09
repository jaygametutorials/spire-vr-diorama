# Installs Spire VR Diorama into Slay the Spire 2.
#   .\install.ps1                      (finds the game in your Steam libraries)
#   .\install.ps1 -GameDir "X:\...\Slay the Spire 2"
param(
    [string]$GameDir = "",
    [switch]$Build
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "find-game.ps1")
if (-not $GameDir) { $GameDir = Find-GameDir }
if (-not $GameDir) { throw "Could not find Slay the Spire 2 in your Steam libraries. Run again with -GameDir `"<your game folder>`"." }
Write-Host "Game folder: $GameDir"

if (-not (Test-Path (Join-Path $GameDir "SlayTheSpire2.exe"))) {
    throw "SlayTheSpire2.exe not found in '$GameDir'. Pass -GameDir with your install folder."
}

if ($Build) {
    dotnet build (Join-Path $here "StsVr.csproj") -c Release -nologo -p:GameDir="$GameDir"
    if ($LASTEXITCODE -ne 0) { throw "Build failed" }
}

$dll = Join-Path $here "bin\Release\net9.0\StsVr.dll"
if (-not (Test-Path $dll)) { $dll = Join-Path $here "StsVr.dll" }
if (-not (Test-Path $dll)) { throw "StsVr.dll not found. Run with -Build." }

$modDir = Join-Path $GameDir "mods\StsVr"
New-Item -ItemType Directory -Force $modDir | Out-Null
Copy-Item $dll $modDir -Force
Copy-Item (Join-Path $here "StsVr.json") $modDir -Force
Copy-Item (Join-Path $here "override.cfg") $GameDir -Force

Write-Host "Installed to $modDir"
Write-Host "OpenXR enabled via $GameDir\override.cfg"
Write-Host "Start Quest Link / Air Link first, then launch the game from Steam."
