[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$TestOnly
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$sourceDirectory = Join-Path $repositoryRoot 'src\GW2Citadel.ArcExtension'
# Keep the native build tree short enough for MSBuild's generated tracking paths.
$buildDirectory = 'C:\.gw2citadel-build\arc-extension'
$cmakePath = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
$ctestPath = Join-Path (Split-Path -Parent $cmakePath) 'ctest.exe'

if (-not (Test-Path -LiteralPath $cmakePath) -or -not (Test-Path -LiteralPath $ctestPath)) {
    throw 'CMake and CTest from Visual Studio Build Tools were not found.'
}

& $cmakePath -S $sourceDirectory -B $buildDirectory -A x64
if ($LASTEXITCODE -ne 0) { throw 'CMake configuration failed.' }

& $cmakePath --build $buildDirectory --config $Configuration --target extension_lifecycle_tests --clean-first
if ($LASTEXITCODE -ne 0) { throw 'Native lifecycle test build failed.' }

& $cmakePath --build $buildDirectory --config $Configuration --target event_converter_tests
if ($LASTEXITCODE -ne 0) { throw 'Native event converter test build failed.' }

& $cmakePath --build $buildDirectory --config $Configuration --target pipe_server_tests
if ($LASTEXITCODE -ne 0) { throw 'Native pipe server test build failed.' }

& $ctestPath --test-dir $buildDirectory -C $Configuration --output-on-failure
if ($LASTEXITCODE -ne 0) { throw 'Native lifecycle tests failed.' }

if (-not $TestOnly) {
    & $cmakePath --build $buildDirectory --config $Configuration --target arcdps_gw2citadel
    if ($LASTEXITCODE -ne 0) { throw 'Native extension build failed.' }

    $dllPath = Join-Path $buildDirectory "$Configuration\arcdps_gw2citadel.dll"
    $bytes = [System.IO.File]::ReadAllBytes($dllPath)
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
    $machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
    if ($machine -ne 0x8664) { throw 'The extension DLL is not AMD64.' }
    Write-Output "Built AMD64 extension: $dllPath"
}
