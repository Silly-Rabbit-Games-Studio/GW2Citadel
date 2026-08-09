[CmdletBinding()]
param(
    [string]$GamePath,
    [switch]$CheckOnly,
    [switch]$Restore,
    [switch]$LibraryMode,
    [switch]$RunUpdateScheduler,
    [int]$MaximumUpdateChecks = 0,
    [string]$ManifestPath
)

$ErrorActionPreference = 'Stop'
$script:GW2CitadelScriptRoot = [IO.Path]::GetDirectoryName($MyInvocation.MyCommand.Path)
if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = Join-Path $script:GW2CitadelScriptRoot 'artifacts\manifests\GW2Citadel-visible-marker-preview.json'
}
$script:GW2CitadelRepositoryOrigin = 'https://github.com/gameforgecollective/GW2Citadel'
$script:GW2CitadelKnownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$script:GW2CitadelUpdateInterval = [timespan]::FromMinutes(20)
$script:ArcDpsVersionUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.version'
$script:ArcDpsMd5Url = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.md5sum'
$script:ArcDpsDownloadUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll'
$script:RequiredCompatibilityComponents = @(
    'arcDPS', 'bridge', 'healing', 'boon', 'extras',
    'citadelClient', 'recognitionData', 'cacheSchema'
)

function Get-GW2CitadelUpdaterRoot {
    $localData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    if ([string]::IsNullOrWhiteSpace($localData)) {
        throw 'A private local application-data directory is required for update staging.'
    }
    Join-Path $localData 'GW2Citadel\Updater'
}

function Test-GW2CitadelRepositoryUrl {
    param([Parameter(Mandatory = $true)][string]$Url)

    try { $uri = [uri]$Url } catch { return $false }
    if (-not $uri.IsAbsoluteUri -or $uri.Scheme -cne 'https' -or $uri.Host -cne 'github.com') { return $false }
    $path = $uri.AbsolutePath.TrimEnd('/')
    $expected = '/gameforgecollective/GW2Citadel'
    return $path -ceq $expected -or $path.StartsWith("$expected/", [StringComparison]::Ordinal)
}

function Test-GW2CitadelSha256 {
    param([AllowNull()][string]$Value)
    return -not [string]::IsNullOrWhiteSpace($Value) -and $Value -cmatch '^[A-Fa-f0-9]{64}$'
}

function Read-GW2CitadelManifest {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Compatibility manifest not found: $Path" }
    $manifest = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    Assert-GW2CitadelManifest -Manifest $manifest
    return $manifest
}

function Test-GW2CitadelManifest {
    param([Parameter(Mandatory = $true)]$Manifest)

    try {
        if ($Manifest.repositoryOrigin -cne $script:GW2CitadelRepositoryOrigin) { return $false }
        if ($Manifest.manifestVersion -ne 1) { return $false }
        if (-not $Manifest.schedule.startupCheck -or $Manifest.schedule.intervalMinutes -ne 20) { return $false }
        if (-not (Test-GW2CitadelRepositoryUrl -Url $Manifest.updateFeedUrl)) { return $false }
        if (-not (Test-GW2CitadelRepositoryUrl -Url $Manifest.release.downloadUrl)) { return $false }
        if ([string]::IsNullOrWhiteSpace($Manifest.release.version)) { return $false }

        $artifacts = @($Manifest.release.artifacts)
        if ($artifacts.Count -eq 0) { return $false }
        foreach ($artifact in $artifacts) {
            if ([string]::IsNullOrWhiteSpace($artifact.name) -or [IO.Path]::GetFileName($artifact.name) -cne $artifact.name) { return $false }
            if (-not (Test-GW2CitadelSha256 -Value $artifact.sha256)) { return $false }
        }

        if ($Manifest.providers.arcDps.versionUrl -cne $script:ArcDpsVersionUrl) { return $false }
        if ($Manifest.providers.arcDps.md5Url -cne $script:ArcDpsMd5Url) { return $false }
        if ($Manifest.providers.arcDps.downloadUrl -cne $script:ArcDpsDownloadUrl) { return $false }
        if ($Manifest.providers.bridge.sha256 -cne $script:GW2CitadelKnownBridgeHash) { return $false }

        foreach ($set in @($Manifest.compatibilitySets)) {
            $names = @($set.components | ForEach-Object { $_.name })
            foreach ($required in $script:RequiredCompatibilityComponents) {
                if ($names -cnotcontains $required) { return $false }
            }
            foreach ($component in @($set.components)) {
                if (-not (Test-GW2CitadelSha256 -Value $component.sha256)) { return $false }
            }
        }

        foreach ($path in @($Manifest.protectedGamePaths)) {
            if (Test-GW2CitadelManagedPath -RelativePath $path) { return $false }
        }
        return $true
    }
    catch { return $false }
}

function Assert-GW2CitadelManifest {
    param([Parameter(Mandatory = $true)]$Manifest)
    if (-not (Test-GW2CitadelManifest -Manifest $Manifest)) {
        throw 'The update manifest failed its fixed-origin, SHA-256, or compatibility validation.'
    }
}

function New-GW2CitadelUpdateSchedule {
    param([datetimeoffset]$Now = [datetimeoffset]::Now)
    [pscustomobject]@{
        StartupCheckDue = $true
        Interval = $script:GW2CitadelUpdateInterval
        NextCheck = $Now.Add($script:GW2CitadelUpdateInterval)
    }
}

function Enter-GW2CitadelUpdateLock {
    param([Parameter(Mandatory = $true)][string]$LockPath)

    $directory = Split-Path -Parent $LockPath
    if ($directory -and -not (Test-Path -LiteralPath $directory)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }
    try {
        return [IO.File]::Open($LockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    }
    catch [IO.IOException] { return $null }
}

function ConvertTo-GW2CitadelVersionParts {
    param([Parameter(Mandatory = $true)][string]$Version)

    $text = $Version.TrimStart('v')
    if ($text -notmatch '^(?<core>\d+\.\d+\.\d+)(?:-preview\.(?<preview>\d+))?$') {
        throw "Unsupported GW2Citadel version: $Version"
    }
    [pscustomobject]@{
        Core = [version]$Matches.core
        IsPreview = $Matches.preview -ne $null -and $Matches.preview -ne ''
        Preview = if ($Matches.preview) { [int]$Matches.preview } else { 0 }
    }
}

function Test-GW2CitadelVersionNewer {
    param(
        [Parameter(Mandatory = $true)][string]$Candidate,
        [Parameter(Mandatory = $true)][string]$Current
    )

    $candidateParts = ConvertTo-GW2CitadelVersionParts -Version $Candidate
    $currentParts = ConvertTo-GW2CitadelVersionParts -Version $Current
    if ($candidateParts.Core -gt $currentParts.Core) { return $true }
    if ($candidateParts.Core -lt $currentParts.Core) { return $false }
    if (-not $candidateParts.IsPreview -and $currentParts.IsPreview) { return $true }
    if ($candidateParts.IsPreview -and -not $currentParts.IsPreview) { return $false }
    return $candidateParts.Preview -gt $currentParts.Preview
}

function Stage-GW2CitadelPackage {
    param(
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)]$Release,
        [string]$StagingRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'staging'),
        [scriptblock]$DownloadAction
    )

    if (-not (Test-GW2CitadelVersionNewer -Candidate $Release.version -Current $CurrentVersion)) {
        return [pscustomobject]@{ Status = 'Current'; PackagePath = $null; Version = $CurrentVersion }
    }
    if (-not (Test-GW2CitadelRepositoryUrl -Url $Release.downloadUrl)) {
        throw 'The package URL is outside the fixed GameForge Collective repository.'
    }
    $artifact = @($Release.artifacts | Where-Object { $_.name -like '*.zip' }) | Select-Object -First 1
    if (-not $artifact -or -not (Test-GW2CitadelSha256 -Value $artifact.sha256)) {
        throw 'The newer package has no valid SHA-256 entry.'
    }
    if ([IO.Path]::GetFileName($artifact.name) -cne $artifact.name) { throw 'Unsafe artifact name.' }

    if (-not $DownloadAction) {
        $DownloadAction = { param($uri, $destination) Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $destination }
    }
    New-Item -ItemType Directory -Path $StagingRoot -Force | Out-Null
    $incoming = Join-Path $StagingRoot ('.incoming-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        & $DownloadAction $Release.downloadUrl $incoming
        if (-not (Test-Path -LiteralPath $incoming -PathType Leaf)) { throw 'The package download produced no file.' }
        $observed = (Get-FileHash -LiteralPath $incoming -Algorithm SHA256).Hash
        if ($observed -cne $artifact.sha256) { throw 'The downloaded package SHA-256 did not match the manifest.' }

        $versionDirectory = Join-Path $StagingRoot $Release.version
        New-Item -ItemType Directory -Path $versionDirectory -Force | Out-Null
        $destination = Join-Path $versionDirectory $artifact.name
        Move-Item -LiteralPath $incoming -Destination $destination -Force
        return [pscustomobject]@{ Status = 'Staged'; PackagePath = $destination; Version = $Release.version; Sha256 = $observed }
    }
    finally {
        if (Test-Path -LiteralPath $incoming) { Remove-Item -LiteralPath $incoming -Force }
    }
}

function Get-GW2CitadelRunningProcessNames {
    @(
        Get-Process -Name 'Gw2-64', 'Gw2', 'ArenaNet', 'GW2Citadel' -ErrorAction SilentlyContinue |
            ForEach-Object { $_.ProcessName }
    )
}

function Test-GW2CitadelProcessActive {
    param(
        [string[]]$RunningProcessNames,
        [string[]]$BlockedNames
    )
    foreach ($name in @($RunningProcessNames)) {
        foreach ($blocked in @($BlockedNames)) {
            if ($name -ieq $blocked) { return $true }
        }
    }
    return $false
}

function Assert-GW2CitadelInstallAllowed {
    param([string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames))
    if (Test-GW2CitadelProcessActive -RunningProcessNames $RunningProcessNames -BlockedNames @('Gw2-64', 'Gw2', 'ArenaNet', 'GW2Citadel')) {
        throw 'Close the Guild Wars 2 launcher, Guild Wars 2, and GW2Citadel before installing a staged update.'
    }
}

function Assert-GW2CitadelRepairAllowed {
    param([string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames))
    if (Test-GW2CitadelProcessActive -RunningProcessNames $RunningProcessNames -BlockedNames @('Gw2-64', 'Gw2', 'ArenaNet', 'GW2Citadel')) {
        throw 'Close the Guild Wars 2 launcher, Guild Wars 2, and GW2Citadel before repairing add-on files.'
    }
}

function Test-GW2CitadelCompatibilitySet {
    param(
        [Parameter(Mandatory = $true)]$Set,
        [Parameter(Mandatory = $true)][hashtable]$ObservedHashes
    )

    $components = @($Set.components)
    foreach ($required in $script:RequiredCompatibilityComponents) {
        $entry = @($components | Where-Object { $_.name -ceq $required }) | Select-Object -First 1
        if (-not $entry -or -not (Test-GW2CitadelSha256 -Value $entry.sha256)) { return $false }
        if (-not $ObservedHashes.ContainsKey($required)) { return $false }
        if ([string]$ObservedHashes[$required] -cne [string]$entry.sha256) { return $false }
    }
    return $true
}

function Get-ArcDpsCompatibilityStatus {
    param(
        [string]$InstalledVersion,
        [string]$ObservedVersion,
        [string]$InstalledMd5,
        [string]$ObservedMd5,
        [Parameter(Mandatory = $true)][string]$ObservedSha256,
        [object[]]$CompatibilitySets = @(),
        [hashtable]$ObservedComponentHashes
    )

    $updateFound = $InstalledVersion -cne $ObservedVersion -or $InstalledMd5 -cne $ObservedMd5
    if (-not $updateFound) {
        return [pscustomobject]@{ UpdateFound = $false; CanStage = $false; Status = 'Current' }
    }

    foreach ($set in @($CompatibilitySets)) {
        $arcEntry = @($set.components | Where-Object { $_.name -ceq 'arcDPS' }) | Select-Object -First 1
        if ($arcEntry -and $arcEntry.sha256 -ceq $ObservedSha256 -and $ObservedComponentHashes) {
            if (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $ObservedComponentHashes) {
                return [pscustomobject]@{ UpdateFound = $true; CanStage = $true; Status = 'Verified for staging'; CompatibilitySet = $set }
            }
        }
    }
    return [pscustomobject]@{ UpdateFound = $true; CanStage = $false; Status = 'arcDPS update found - compatibility pending' }
}

function Get-DeltaConnectedArcDpsMetadata {
    param([scriptblock]$ReadTextAction)

    if (-not $ReadTextAction) {
        $ReadTextAction = {
            param($uri)
            (Invoke-WebRequest -UseBasicParsing -Uri $uri).Content.Trim()
        }
    }
    [pscustomobject]@{
        Version = (& $ReadTextAction $script:ArcDpsVersionUrl).Trim()
        Md5 = (& $ReadTextAction $script:ArcDpsMd5Url).Trim()
        VersionUrl = $script:ArcDpsVersionUrl
        Md5Url = $script:ArcDpsMd5Url
        DownloadUrl = $script:ArcDpsDownloadUrl
    }
}

function Stage-GW2CitadelCompatibilitySet {
    param(
        [Parameter(Mandatory = $true)]$Set,
        [Parameter(Mandatory = $true)][hashtable]$SourcePaths,
        [string]$StagingRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'provider-staging'),
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelInstallAllowed -RunningProcessNames $RunningProcessNames
    $hashes = @{}
    foreach ($required in $script:RequiredCompatibilityComponents) {
        if (-not $SourcePaths.ContainsKey($required) -or -not (Test-Path -LiteralPath $SourcePaths[$required] -PathType Leaf)) {
            throw "Compatibility source is missing: $required"
        }
        $hashes[$required] = (Get-FileHash -LiteralPath $SourcePaths[$required] -Algorithm SHA256).Hash
    }
    if (-not (Test-GW2CitadelCompatibilitySet -Set $Set -ObservedHashes $hashes)) {
        throw 'Compatibility Pending: one or more provider SHA-256 values are not an exact manifest match.'
    }

    $incoming = Join-Path $StagingRoot ('.incoming-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $incoming -Force | Out-Null
    try {
        foreach ($required in $script:RequiredCompatibilityComponents) {
            Copy-Item -LiteralPath $SourcePaths[$required] -Destination (Join-Path $incoming ([IO.Path]::GetFileName($SourcePaths[$required])))
        }
        $final = Join-Path $StagingRoot ([string]$Set.gameBuild)
        if (Test-Path -LiteralPath $final) { throw 'A verified provider set is already staged for this build.' }
        Move-Item -LiteralPath $incoming -Destination $final
        return [pscustomobject]@{ Status = 'Staged'; Path = $final; GameBuild = $Set.gameBuild }
    }
    finally {
        if (Test-Path -LiteralPath $incoming) { Remove-Item -LiteralPath $incoming -Recurse -Force }
    }
}

function Test-GW2CitadelManagedPath {
    param([Parameter(Mandatory = $true)][string]$RelativePath)

    if ([string]::IsNullOrWhiteSpace($RelativePath) -or [IO.Path]::IsPathRooted($RelativePath)) { return $false }
    $normalized = $RelativePath.Replace('/', '\').TrimStart('\')
    if ($normalized -match '(^|\\)\.\.(\\|$)') { return $false }
    $name = [IO.Path]::GetFileName($normalized)
    $extension = [IO.Path]::GetExtension($name)
    if ($name -imatch '^Gw2(?:-64)?\.exe$') { return $false }
    if ($extension -ieq '.dat' -or $extension -ieq '.pkg') { return $false }
    if ($extension -ieq '.patch' -and -not $normalized.StartsWith('patches\arcdps-bridge-v1.0.4-shutdown-fix\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($name -imatch '^ArenaNet(?:Launcher)?\.') { return $false }
    return $true
}

function Get-GW2CitadelGameBuild {
    param([Parameter(Mandatory = $true)][string]$GamePath)

    $gameExecutable = Join-Path $GamePath 'Gw2-64.exe'
    if (-not (Test-Path -LiteralPath $gameExecutable -PathType Leaf)) { return $null }
    return (Get-Item -LiteralPath $gameExecutable).VersionInfo.FileVersion
}

function Get-GW2CitadelGameBuildStatus {
    param(
        [AllowNull()][string]$PreviousBuild,
        [AllowNull()][string]$CurrentBuild,
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    $changed = -not [string]::IsNullOrWhiteSpace($PreviousBuild) -and $PreviousBuild -cne $CurrentBuild
    $launcherOrGameActive = Test-GW2CitadelProcessActive -RunningProcessNames $RunningProcessNames -BlockedNames @('ArenaNet', 'Gw2-64', 'Gw2')
    [pscustomobject]@{
        BuildChanged = $changed
        CanInstallAddons = -not ($changed -and $launcherOrGameActive)
        Status = if ($changed -and $launcherOrGameActive) { 'Official launcher update pending' } elseif ($changed) { 'Ready for compatibility validation' } else { 'Unchanged' }
    }
}

function Test-GW2CitadelPathWithinRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$Path
    )
    $fullRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    $fullPath = [IO.Path]::GetFullPath($Path)
    return $fullPath.StartsWith($fullRoot, [StringComparison]::OrdinalIgnoreCase)
}

function Install-GW2CitadelBridgeRepair {
    param(
        [Parameter(Mandatory = $true)][string]$GamePath,
        [Parameter(Mandatory = $true)][string]$PayloadPath,
        [Parameter(Mandatory = $true)][string]$ExpectedSha256,
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelRepairAllowed -RunningProcessNames $RunningProcessNames
    if ($ExpectedSha256 -cne $script:GW2CitadelKnownBridgeHash) { throw 'The bridge hash is not the retained v1.0.4 shutdown-fix hash.' }
    if (-not (Test-Path -LiteralPath $PayloadPath -PathType Leaf)) { throw 'The verified bridge repair payload is missing.' }
    if ((Get-FileHash -LiteralPath $PayloadPath -Algorithm SHA256).Hash -cne $ExpectedSha256) {
        throw 'The bridge repair payload failed SHA-256 verification.'
    }

    $bridge = Join-Path $GamePath 'arcdps_bridge.dll'
    $backup = $null
    if (Test-Path -LiteralPath $bridge -PathType Leaf) {
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fffffff'
        $backup = "$bridge.gw2citadel-backup-$stamp"
        Copy-Item -LiteralPath $bridge -Destination $backup
    }
    $incoming = "$bridge.gw2citadel-new-$([guid]::NewGuid().ToString('N'))"
    try {
        Copy-Item -LiteralPath $PayloadPath -Destination $incoming
        if ((Get-FileHash -LiteralPath $incoming -Algorithm SHA256).Hash -cne $ExpectedSha256) { throw 'The prepared bridge repair failed verification.' }
        Copy-Item -LiteralPath $incoming -Destination $bridge -Force
        if ((Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash -cne $ExpectedSha256) { throw 'The installed bridge failed verification.' }
        return [pscustomobject]@{ BridgePath = $bridge; BackupPath = $backup; Sha256 = $ExpectedSha256 }
    }
    catch {
        if ($backup -and (Test-Path -LiteralPath $backup)) { Copy-Item -LiteralPath $backup -Destination $bridge -Force }
        throw
    }
    finally {
        if (Test-Path -LiteralPath $incoming) { Remove-Item -LiteralPath $incoming -Force }
    }
}

function Restore-GW2CitadelBridgeBackup {
    param(
        [Parameter(Mandatory = $true)][string]$GamePath,
        [Parameter(Mandatory = $true)][string]$BackupPath,
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelRepairAllowed -RunningProcessNames $RunningProcessNames
    if (-not (Test-Path -LiteralPath $BackupPath -PathType Leaf)) { throw 'No bridge backup was found.' }
    $bridge = Join-Path $GamePath 'arcdps_bridge.dll'
    $expected = (Get-FileHash -LiteralPath $BackupPath -Algorithm SHA256).Hash
    Copy-Item -LiteralPath $BackupPath -Destination $bridge -Force
    if ((Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash -cne $expected) { throw 'Bridge restore verification failed.' }
    [pscustomobject]@{ BridgePath = $bridge; BackupPath = $BackupPath; Sha256 = $expected }
}

function Repair-GW2CitadelCacheSchema {
    param(
        [string]$DataRoot = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'GW2Citadel'),
        [Parameter(Mandatory = $true)][int]$ExpectedVersion,
        [string[]]$DisposableRelativePaths = @('marker-cache\recognition', 'marker-cache\frames')
    )

    $cacheRoot = Join-Path $DataRoot 'marker-cache'
    $schemaPath = Join-Path $cacheRoot 'cache-schema.json'
    $currentVersion = $null
    if (Test-Path -LiteralPath $schemaPath -PathType Leaf) {
        try { $currentVersion = (Get-Content -LiteralPath $schemaPath -Raw | ConvertFrom-Json).schemaVersion } catch { $currentVersion = $null }
    }
    if ($currentVersion -eq $ExpectedVersion) {
        return [pscustomobject]@{ Rebuilt = $false; SchemaPath = $schemaPath }
    }

    New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
    foreach ($relative in @($DisposableRelativePaths)) {
        if ([IO.Path]::IsPathRooted($relative) -or $relative -match '(^|\\)\.\.(\\|$)') { throw 'Unsafe disposable-cache path.' }
        $target = Join-Path $DataRoot $relative
        if (-not (Test-GW2CitadelPathWithinRoot -Root $DataRoot -Path $target)) { throw 'Disposable-cache path escaped the data root.' }
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
        New-Item -ItemType Directory -Path $target -Force | Out-Null
    }
    [pscustomobject]@{ schemaVersion = $ExpectedVersion; rebuiltUtc = [datetime]::UtcNow.ToString('o') } |
        ConvertTo-Json | Set-Content -LiteralPath $schemaPath -Encoding UTF8
    return [pscustomobject]@{ Rebuilt = $true; SchemaPath = $schemaPath }
}

function Test-GW2CitadelPackageFiles {
    param(
        [Parameter(Mandatory = $true)][string]$ExtractedRoot,
        [Parameter(Mandatory = $true)]$FileManifest
    )

    foreach ($file in @($FileManifest.files)) {
        if (-not (Test-GW2CitadelManagedPath -RelativePath $file.path)) { return $false }
        if (-not (Test-GW2CitadelSha256 -Value $file.sha256)) { return $false }
        $candidate = Join-Path $ExtractedRoot $file.path
        if (-not (Test-GW2CitadelPathWithinRoot -Root $ExtractedRoot -Path $candidate)) { return $false }
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { return $false }
        if ((Get-FileHash -LiteralPath $candidate -Algorithm SHA256).Hash -cne $file.sha256) { return $false }
    }
    return $true
}

function Install-GW2CitadelStagedPackage {
    param(
        [Parameter(Mandatory = $true)][string]$PackagePath,
        [Parameter(Mandatory = $true)][string]$ExpectedPackageSha256,
        [Parameter(Mandatory = $true)][string]$InstallRoot,
        [string]$BackupRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'backups'),
        [string]$DataRoot,
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelInstallAllowed -RunningProcessNames $RunningProcessNames
    if (-not (Test-GW2CitadelSha256 -Value $ExpectedPackageSha256)) { throw 'The staged package has no valid expected SHA-256.' }
    if ((Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash -cne $ExpectedPackageSha256) { throw 'The staged package failed SHA-256 verification.' }

    $workRoot = Join-Path (Get-GW2CitadelUpdaterRoot) ('install-' + [guid]::NewGuid().ToString('N'))
    $extractRoot = Join-Path $workRoot 'payload'
    New-Item -ItemType Directory -Path $extractRoot -Force | Out-Null
    try {
        Expand-Archive -LiteralPath $PackagePath -DestinationPath $extractRoot
        $fileManifestPath = Join-Path $extractRoot 'preview-files.sha256.json'
        if (-not (Test-Path -LiteralPath $fileManifestPath -PathType Leaf)) { throw 'The package file manifest is missing.' }
        $fileManifest = Get-Content -LiteralPath $fileManifestPath -Raw | ConvertFrom-Json
        if (-not (Test-GW2CitadelPackageFiles -ExtractedRoot $extractRoot -FileManifest $fileManifest)) {
            throw 'The extracted package failed file-hash or game-file-boundary validation.'
        }

        $backup = Join-Path $BackupRoot ((Get-Date -Format 'yyyyMMdd-HHmmss-fffffff') + '-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        New-Item -ItemType Directory -Path $InstallRoot -Force | Out-Null
        $journal = @()
        try {
            foreach ($file in @($fileManifest.files)) {
                $destination = Join-Path $InstallRoot $file.path
                if (-not (Test-GW2CitadelPathWithinRoot -Root $InstallRoot -Path $destination)) { throw 'Install path escaped the application root.' }
                $destinationDirectory = Split-Path -Parent $destination
                New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
                $existed = Test-Path -LiteralPath $destination -PathType Leaf
                $backupFile = Join-Path $backup $file.path
                if ($existed) {
                    New-Item -ItemType Directory -Path (Split-Path -Parent $backupFile) -Force | Out-Null
                    Copy-Item -LiteralPath $destination -Destination $backupFile
                }
                $journal += [pscustomobject]@{ Destination = $destination; Existed = $existed; Backup = $backupFile }
                Copy-Item -LiteralPath (Join-Path $extractRoot $file.path) -Destination $destination -Force
            }

            foreach ($file in @($fileManifest.files)) {
                $installed = Join-Path $InstallRoot $file.path
                if ((Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -cne $file.sha256) { throw "Post-install verification failed for $($file.path)." }
            }
            if ($DataRoot -and $fileManifest.cacheSchema) {
                Repair-GW2CitadelCacheSchema -DataRoot $DataRoot -ExpectedVersion $fileManifest.cacheSchema.version -DisposableRelativePaths @($fileManifest.cacheSchema.disposablePaths) | Out-Null
            }
            return [pscustomobject]@{ Status = 'Installed'; BackupPath = $backup; PackageSha256 = $ExpectedPackageSha256 }
        }
        catch {
            for ($index = $journal.Count - 1; $index -ge 0; $index--) {
                $item = $journal[$index]
                if ($item.Existed -and (Test-Path -LiteralPath $item.Backup)) {
                    Copy-Item -LiteralPath $item.Backup -Destination $item.Destination -Force
                }
                elseif (-not $item.Existed -and (Test-Path -LiteralPath $item.Destination)) {
                    Remove-Item -LiteralPath $item.Destination -Force
                }
            }
            throw
        }
    }
    finally {
        if (Test-Path -LiteralPath $workRoot) { Remove-Item -LiteralPath $workRoot -Recurse -Force }
    }
}

function Invoke-GW2CitadelUpdateCheck {
    param(
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)][string]$FeedUrl,
        [string]$UpdaterRoot = (Get-GW2CitadelUpdaterRoot),
        [scriptblock]$DownloadAction
    )

    if (-not (Test-GW2CitadelRepositoryUrl -Url $FeedUrl)) { throw 'The update feed is outside the fixed repository.' }
    $lock = Enter-GW2CitadelUpdateLock -LockPath (Join-Path $UpdaterRoot 'update-check.lock')
    if (-not $lock) { return [pscustomobject]@{ Status = 'Already checking' } }
    try {
        New-Item -ItemType Directory -Path $UpdaterRoot -Force | Out-Null
        $manifestTemp = Join-Path $UpdaterRoot ('.manifest-' + [guid]::NewGuid().ToString('N') + '.json')
        try {
            if (-not $DownloadAction) {
                $DownloadAction = { param($uri, $destination) Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $destination }
            }
            & $DownloadAction $FeedUrl $manifestTemp
            $remoteManifest = Read-GW2CitadelManifest -Path $manifestTemp
            return Stage-GW2CitadelPackage -CurrentVersion $CurrentVersion -Release $remoteManifest.release -StagingRoot (Join-Path $UpdaterRoot 'staging')
        }
        finally {
            if (Test-Path -LiteralPath $manifestTemp) { Remove-Item -LiteralPath $manifestTemp -Force }
        }
    }
    finally { $lock.Dispose() }
}

function Start-GW2CitadelUpdateScheduler {
    param(
        [Parameter(Mandatory = $true)][scriptblock]$CheckAction,
        [int]$MaximumChecks = 0,
        [scriptblock]$WaitAction
    )

    if (-not $WaitAction) { $WaitAction = { param($duration) Start-Sleep -Seconds ([int]$duration.TotalSeconds) } }
    $count = 0
    while ($MaximumChecks -eq 0 -or $count -lt $MaximumChecks) {
        & $CheckAction
        $count++
        if ($MaximumChecks -ne 0 -and $count -ge $MaximumChecks) { break }
        & $WaitAction $script:GW2CitadelUpdateInterval
    }
}

function Find-Gw2Path {
    param([string]$RequestedPath)

    if ($RequestedPath) { return $RequestedPath }
    $running = Get-Process -Name 'Gw2-64', 'Gw2' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($running -and $running.Path) { return Split-Path -Parent $running.Path }
    $candidates = @('G:\Guild wars 2', 'C:\Guild Wars 2', 'C:\Program Files\Guild Wars 2', 'C:\Program Files (x86)\Guild Wars 2')
    return $candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Gw2-64.exe') } | Select-Object -First 1
}

function Invoke-GW2CitadelBridgeSelfRepair {
    param(
        [string]$RequestedGamePath,
        [switch]$OnlyCheck,
        [switch]$RestoreBackup
    )

    $resolvedGamePath = Find-Gw2Path $RequestedGamePath
    if (-not $resolvedGamePath -or -not (Test-Path -LiteralPath (Join-Path $resolvedGamePath 'Gw2-64.exe'))) {
        throw 'Guild Wars 2 was not found. Run with -GamePath followed by the Guild Wars 2 folder.'
    }
    $bridge = Join-Path $resolvedGamePath 'arcdps_bridge.dll'
    $config = Join-Path $resolvedGamePath 'arcdps_bridge.ini'
    $payload = Join-Path $script:GW2CitadelScriptRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix\arcdps_bridge.dll'
    $bridgeHealthy = (Test-Path -LiteralPath $bridge) -and ((Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash -ceq $script:GW2CitadelKnownBridgeHash)
    $requiredConfig = @('enabled = true', 'arcDPS = true', 'extras = true')
    $configText = if (Test-Path -LiteralPath $config) { Get-Content -LiteralPath $config -Raw } else { '' }
    $configHealthy = -not ($requiredConfig | Where-Object { $configText -notmatch [regex]::Escape($_) })

    Write-Host "Guild Wars 2: $resolvedGamePath"
    Write-Host "Bridge: $(if ($bridgeHealthy) { 'healthy' } else { 'repair needed' })"
    Write-Host "Configuration: $(if ($configHealthy) { 'healthy' } else { 'repair needed' })"
    if ($OnlyCheck -or ($bridgeHealthy -and $configHealthy)) { return }

    Assert-GW2CitadelRepairAllowed
    if ($RestoreBackup) {
        $backup = Get-ChildItem -LiteralPath $resolvedGamePath -Filter 'arcdps_bridge.dll.gw2citadel-backup-*' |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $backup) { throw 'No bridge backup was found.' }
        Restore-GW2CitadelBridgeBackup -GamePath $resolvedGamePath -BackupPath $backup.FullName | Out-Null
        $configBackup = Get-ChildItem -LiteralPath $resolvedGamePath -Filter 'arcdps_bridge.ini.gw2citadel-backup-*' |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($configBackup) { Copy-Item -LiteralPath $configBackup.FullName -Destination $config -Force }
        Write-Host "Restored $($backup.Name)" -ForegroundColor Green
        return
    }

    $answer = Read-Host 'Repair the bridge and configuration now? Type YES to continue'
    if ($answer -cne 'YES') { Write-Host 'No files were changed.'; return }
    $repair = Install-GW2CitadelBridgeRepair -GamePath $resolvedGamePath -PayloadPath $payload -ExpectedSha256 $script:GW2CitadelKnownBridgeHash
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fffffff'
    if (Test-Path -LiteralPath $config) { Copy-Item -LiteralPath $config -Destination "$config.gw2citadel-backup-$stamp" }
    @'
[general]
enabled = true
arcDPS = true
extras = true

[server]
maxClients = 32
clientTimeoutTimer = 120000
msgQueueSize = 64
'@ | Set-Content -LiteralPath $config -Encoding ASCII
    Write-Host "GW2Citadel bridge self-repair completed and verified. Backup: $($repair.BackupPath)" -ForegroundColor Green
}

if (-not $LibraryMode) {
    if ($RunUpdateScheduler) {
        $version = '0.2.0-preview.4'
        $feed = "$script:GW2CitadelRepositoryOrigin/releases/latest/download/GW2Citadel-visible-marker-preview.json"
        if (Test-Path -LiteralPath $ManifestPath -PathType Leaf) {
            $localManifest = Read-GW2CitadelManifest -Path $ManifestPath
            $version = $localManifest.installedVersion
            $feed = $localManifest.updateFeedUrl
        }
        Start-GW2CitadelUpdateScheduler -MaximumChecks $MaximumUpdateChecks -CheckAction {
            try { Invoke-GW2CitadelUpdateCheck -CurrentVersion $version -FeedUrl $feed | Format-List | Out-Host }
            catch { Write-Warning $_.Exception.Message }
        }
    }
    else {
        Invoke-GW2CitadelBridgeSelfRepair -RequestedGamePath $GamePath -OnlyCheck:$CheckOnly -RestoreBackup:$Restore
    }
}
