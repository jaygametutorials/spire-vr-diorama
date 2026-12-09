# Shared by install.ps1 and uninstall.ps1: finds Slay the Spire 2 in your Steam libraries.
function Find-GameDir {
    $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
    $libs = @()
    if ($steam) {
        $libs += $steam
        $vdf = Join-Path $steam "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            foreach ($m in Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"') {
                $libs += ($m.Matches[0].Groups[1].Value -replace '\\+', '\')
            }
        }
    }
    foreach ($lib in $libs | Select-Object -Unique) {
        $dir = Join-Path $lib "steamapps\common\Slay the Spire 2"
        if (Test-Path (Join-Path $dir "SlayTheSpire2.exe")) { return $dir }
    }
    return $null
}
