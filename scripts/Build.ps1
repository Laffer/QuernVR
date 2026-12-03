param([Parameter(Mandatory)][string]$GamePath)

$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$binDir = Join-Path $workspace 'bin'
$buildDir = Join-Path $workspace 'build\native'
$managedDir = Join-Path ((Resolve-Path -LiteralPath $GamePath).Path) 'Quern_Data\Managed'
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'A .NET SDK is needed to build the managed plugin.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$references = 'mscorlib', 'System', 'UnityEngine', 'Assembly-CSharp-firstpass' | ForEach-Object {
    '/reference:' + (Resolve-Path -LiteralPath (Join-Path $managedDir "$_.dll")).Path
}
$sources = Get-ChildItem -LiteralPath (Join-Path $workspace 'src') -Filter '*.cs' -File |
    Select-Object -ExpandProperty FullName

New-Item -ItemType Directory -Force -Path $binDir | Out-Null
& dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /langversion:7.3 /optimize+ (
    '/out:' + (Join-Path $binDir 'QuernVR.dll')
) $references $sources
if ($LASTEXITCODE -ne 0) { throw 'Managed plugin build failed.' }

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsMajor = if (Test-Path -LiteralPath $vswhere) {
    (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationVersion) -replace '\..*$', ''
}
$generator = switch ($vsMajor) {
    '18' { 'Visual Studio 18 2026' }
    default { 'Visual Studio 17 2022' }
}
& cmake -S $workspace -B $buildDir -G $generator -A x64
if ($LASTEXITCODE -ne 0) { throw 'Native configuration failed.' }
& cmake --build $buildDir --config Release --target QuernVRNative --parallel
if ($LASTEXITCODE -ne 0) { throw 'Native plugin build failed.' }

Copy-Item -LiteralPath (Join-Path $workspace 'vendor\doorstop\winhttp.dll') -Destination $binDir -Force
Copy-Item -LiteralPath (Join-Path $workspace 'doorstop_config.ini') -Destination $binDir -Force
Write-Host "Built Quern VR in $binDir."
