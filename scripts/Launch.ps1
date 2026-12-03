param(
    [string]$GamePath,
    [ValidateRange(25, 150)][int]$ResolutionPercent = 100,
    [string]$RuntimeManifest,
    [switch]$StageOnly,
    [switch]$StockDynamicBatching
)

$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$runDir = Join-Path $workspace 'run'
$logDir = Join-Path $workspace 'logs'
$binDir = Join-Path $workspace 'bin'
if (Get-Process -Name Quern -ErrorAction SilentlyContinue) {
    throw 'Close Quern before starting the VR launcher.'
}
function Find-SteamQuern {
    # Quern - Undying Thoughts is Steam app 512790.
    $steam = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (!$steam) { return $null }
    $libraries = @($steam)
    $libraryFile = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $libraryFile) {
        $libraries += Select-String -LiteralPath $libraryFile -Pattern '"path"\s+"([^"]+)"' |
            ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\\\', '\' }
    }
    foreach ($library in $libraries) {
        $candidate = Join-Path $library 'steamapps\common\Quern - Undying Thoughts'
        if ((Test-Path -LiteralPath (Join-Path $library 'steamapps\appmanifest_512790.acf')) -and
            (Test-Path -LiteralPath (Join-Path $candidate 'Quern.exe'))) {
            return $candidate
        }
    }
    return $null
}

if ([string]::IsNullOrWhiteSpace($GamePath)) {
    $GamePath = Find-SteamQuern
    if ($GamePath) { Write-Host "Found the Steam copy of Quern at $GamePath." }
}
if ([string]::IsNullOrWhiteSpace($GamePath)) {
    $GamePath = Read-Host 'Enter the full path to the folder containing Quern.exe'
}
if ([string]::IsNullOrWhiteSpace($GamePath)) {
    throw 'Enter the folder containing Quern.exe.'
}
$gameInstall = (Resolve-Path -LiteralPath $GamePath.Trim().Trim('"')).Path
$gamePrefix = $gameInstall.TrimEnd('\') + '\'
if ($gameInstall -eq $runDir -or $runDir.StartsWith($gamePrefix, [StringComparison]::OrdinalIgnoreCase) -or
    $gameInstall.StartsWith($runDir + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose the original Quern installation and extract the mod to a separate folder.'
}

# The GOG and Steam builds share every fingerprinted file except Assembly-CSharp-firstpass.dll,
# whose store integration differs. The types and fields the mod uses are identical in both.
$fingerprints = @{
    'Quern.exe' = '8A11758489519363E8F6F7CB45EE6056CB8807181A9E8EFEF2076B1ADEEAB9C6'
    'Quern_Data\globalgamemanagers' = '08CF35576D7FD78E4A38CA258E6E7B031478D7297121DED563AE8D63F84B6F86'
    'Quern_Data\Managed\Assembly-CSharp.dll' = 'E46F1A38C6C881663F62DE8EE455F4BFB1A41EDF84CEF5BEF34D6AE7045BDFB5'
    'Quern_Data\Managed\UnityEngine.dll' = 'B6CED95BF7508F20AF7225A858E84802031B2F2C85D04A1463B15CE46EBDE755'
    'Quern_Data\Mono\mono.dll' = '9CF241DB163F1DA112057E98E479A17BE7C6723E0C2C4804DCF558A1CA63B295'
}
$firstpassBuilds = @{
    'B4FFB4763208807157ED49B7707AE73CC84A91A9BE94A276726CBCD09CA86521' = 'GOG'
    '7D28C3E268891ACBE9031740F8C0218DC35C6B6D96F363A6A93A4369F10C5B46' = 'Steam'
}
foreach ($file in $fingerprints.Keys) {
    $installed = Join-Path $gameInstall $file
    if (!(Test-Path -LiteralPath $installed -PathType Leaf) -or
        (Get-FileHash -LiteralPath $installed).Hash -ne $fingerprints[$file]) {
        throw "This Quern build differs from the supported GOG and Steam builds at $file."
    }
}
$firstpass = Join-Path $gameInstall 'Quern_Data\Managed\Assembly-CSharp-firstpass.dll'
$build = if (Test-Path -LiteralPath $firstpass -PathType Leaf) {
    $firstpassBuilds[(Get-FileHash -LiteralPath $firstpass).Hash]
}
if (!$build) {
    throw 'This Quern build differs from the supported GOG and Steam builds at Quern_Data\Managed\Assembly-CSharp-firstpass.dll.'
}
Write-Host "Detected the $build build of Quern."

$payload = @('QuernVR.dll', 'QuernVRNative.dll', 'winhttp.dll', 'doorstop_config.ini') |
    ForEach-Object { (Resolve-Path -LiteralPath (Join-Path $binDir $_)).Path }
if ($RuntimeManifest) {
    $RuntimeManifest = (Resolve-Path -LiteralPath $RuntimeManifest).Path
}

New-Item -ItemType Directory -Force -Path $runDir, $logDir | Out-Null
& robocopy (Join-Path $gameInstall 'Quern_Data') (Join-Path $runDir 'Quern_Data') /E /XJ /XF output_log.txt /R:0 /W:0 /NJH /NJS /NDL /NFL /NP
if ($LASTEXITCODE -ge 8) { throw "Copying Quern_Data into the VR workspace failed ($LASTEXITCODE)." }
# steam_appid.txt keeps the Steam API from relaunching the unmodded install through Steam.
$gameFiles = @('Quern.exe', 'Galaxy64.dll', 'GalaxyCSharpGlue.dll', 'steam_api64.dll', 'steam_appid.txt') |
    ForEach-Object { Join-Path $gameInstall $_ } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
if ($build -eq 'Steam' -and !(Test-Path -LiteralPath (Join-Path $gameInstall 'steam_appid.txt'))) {
    Set-Content -LiteralPath (Join-Path $runDir 'steam_appid.txt') -Value '512790' -NoNewline -Encoding Ascii
}
Copy-Item -LiteralPath $gameFiles -Destination $runDir -Force
Copy-Item -LiteralPath $payload -Destination $runDir -Force

# BuildSettings.enableDynamicBatching in the fingerprinted Unity 5.6.4p4 game data.
$settingsFile = 'Quern_Data\globalgamemanagers'
$settings = [IO.File]::ReadAllBytes((Join-Path $gameInstall $settingsFile))
$dynamicBatchingOffset = 0x65EE
if ($settings.Length -ne 102484 -or $settings[$dynamicBatchingOffset] -ne 1) {
    throw 'Quern BuildSettings do not match the supported dynamic batching layout.'
}
if (!$StockDynamicBatching) { $settings[$dynamicBatchingOffset] = 0 }
[IO.File]::WriteAllBytes((Join-Path $runDir $settingsFile), $settings)

if ($StageOnly) {
    Write-Host "Staged Quern VR in $runDir."
    exit 0
}

$launch = New-Object System.Diagnostics.ProcessStartInfo
$launch.FileName = Join-Path $runDir 'Quern.exe'
$launch.WorkingDirectory = $runDir
$launch.UseShellExecute = $false
$launch.Arguments = '-force-d3d11 -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "' +
    (Join-Path $logDir 'Player.log') + '"'
$launch.EnvironmentVariables['QUERNVR_RESOLUTION_PERCENT'] = [string]$ResolutionPercent
$launch.EnvironmentVariables['QUERNVR_LOG'] = Join-Path $logDir 'QuernVR.log'
if ($RuntimeManifest) {
    $launch.EnvironmentVariables['XR_RUNTIME_JSON'] = $RuntimeManifest
}
$game = [System.Diagnostics.Process]::Start($launch)
Write-Host "Quern VR started (PID $($game.Id)). Logs are in $logDir."
