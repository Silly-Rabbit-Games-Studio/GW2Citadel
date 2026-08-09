[CmdletBinding()]
param(
    [string]$GamePath,
    [switch]$CheckOnly,
    [switch]$Restore
)

$ErrorActionPreference = 'Stop'
$knownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$payload = Join-Path $PSScriptRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix\arcdps_bridge.dll'

function Find-Gw2Path {
    param([string]$RequestedPath)

    if ($RequestedPath) { return $RequestedPath }
    $running = Get-Process -Name 'Gw2-64', 'Gw2' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($running -and $running.Path) { return Split-Path -Parent $running.Path }

    $candidates = @(
        'G:\Guild wars 2',
        'C:\Guild Wars 2',
        'C:\Program Files\Guild Wars 2',
        'C:\Program Files (x86)\Guild Wars 2'
    )
    return $candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Gw2-64.exe') } | Select-Object -First 1
}

$GamePath = Find-Gw2Path $GamePath
if (-not $GamePath -or -not (Test-Path -LiteralPath (Join-Path $GamePath 'Gw2-64.exe'))) {
    throw 'Guild Wars 2 was not found. Run with -GamePath followed by the Guild Wars 2 folder.'
}

$bridge = Join-Path $GamePath 'arcdps_bridge.dll'
$config = Join-Path $GamePath 'arcdps_bridge.ini'
$bridgeHealthy = (Test-Path -LiteralPath $bridge) -and ((Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash -eq $knownBridgeHash)
$requiredConfig = @('enabled = true', 'arcDPS = true', 'extras = true')
$configText = if (Test-Path -LiteralPath $config) { Get-Content -LiteralPath $config -Raw } else { '' }
$configHealthy = -not ($requiredConfig | Where-Object { $configText -notmatch [regex]::Escape($_) })

Write-Host "Guild Wars 2: $GamePath"
Write-Host "Bridge: $(if ($bridgeHealthy) { 'healthy' } else { 'repair needed' })"
Write-Host "Configuration: $(if ($configHealthy) { 'healthy' } else { 'repair needed' })"

if ($CheckOnly -or ($bridgeHealthy -and $configHealthy)) { exit 0 }
if (Get-Process -Name 'Gw2-64', 'Gw2' -ErrorAction SilentlyContinue) {
    throw 'Close Guild Wars 2 before repairing arcDPS Bridge.'
}

if ($Restore) {
    $backup = Get-ChildItem -LiteralPath $GamePath -Filter 'arcdps_bridge.dll.gw2citadel-backup-*' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $backup) { throw 'No bridge backup was found.' }
    Copy-Item -LiteralPath $backup.FullName -Destination $bridge -Force
    Write-Host "Restored $($backup.Name)" -ForegroundColor Green
    exit 0
}

$answer = Read-Host 'Repair the bridge and configuration now? Type YES to continue'
if ($answer -cne 'YES') { Write-Host 'No files were changed.'; exit 1 }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if (Test-Path -LiteralPath $bridge) { Copy-Item -LiteralPath $bridge -Destination "$bridge.gw2citadel-backup-$stamp" }
if (Test-Path -LiteralPath $config) { Copy-Item -LiteralPath $config -Destination "$config.gw2citadel-backup-$stamp" }

if (-not (Test-Path -LiteralPath $payload) -or (Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash -ne $knownBridgeHash) {
    throw 'The bundled repair file failed its safety check. No bridge file was replaced.'
}
Copy-Item -LiteralPath $payload -Destination $bridge -Force

$newConfig = @'
[general]
enabled = true
arcDPS = true
extras = true

[server]
maxClients = 32
clientTimeoutTimer = 120000
msgQueueSize = 64
'@
Set-Content -LiteralPath $config -Value $newConfig -Encoding ASCII

if ((Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash -ne $knownBridgeHash) {
    throw 'Repair verification failed. Use -Restore to restore the newest backup.'
}
Write-Host 'GW2Citadel bridge self-repair completed and verified.' -ForegroundColor Green
