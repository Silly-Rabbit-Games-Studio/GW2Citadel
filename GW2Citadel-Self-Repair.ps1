[CmdletBinding()]
param(
    [string]$GamePath,
    [switch]$CheckOnly,
    [switch]$Restore,
    [switch]$LibraryMode,
    [switch]$RunUpdateScheduler,
    [switch]$RunProductionUpdateCheck,
    [switch]$InstallPendingUpdate,
    [int]$MaximumUpdateChecks = 0,
    [string]$ManifestPath,
    [string]$SignaturePath,
    [string]$PublicKeyPath,
    [string]$CurrentVersion = '0.2.0-preview.5',
    [string]$InstallRoot,
    [string]$PendingPlanPath,
    [int]$WaitForProcessId = 0
)

$ErrorActionPreference = 'Stop'
$script:GW2CitadelScriptRoot = [IO.Path]::GetDirectoryName($MyInvocation.MyCommand.Path)
if (-not [string]::IsNullOrWhiteSpace($ManifestPath) -and [string]::IsNullOrWhiteSpace($SignaturePath)) { $SignaturePath = "$ManifestPath.sig" }
if ([string]::IsNullOrWhiteSpace($PublicKeyPath)) {
    $PublicKeyPath = Join-Path $script:GW2CitadelScriptRoot 'trust\visible-marker-preview-signing-public.cer'
}
if ([string]::IsNullOrWhiteSpace($InstallRoot)) { $InstallRoot = $script:GW2CitadelScriptRoot }
$script:GW2CitadelRepositoryOrigin = 'https://github.com/gameforgecollective/GW2Citadel'
$script:GW2CitadelPreviewPublicKeySha256 = '54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638'
$script:GW2CitadelKnownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$script:GW2CitadelUpdateInterval = [timespan]::FromMinutes(20)
$script:ArcDpsVersionUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.version'
$script:ArcDpsMd5Url = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.md5sum'
$script:ArcDpsDownloadUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll'
$script:RequiredCompatibilityComponents = @(
    'arcDPS', 'bridge', 'healing', 'boon', 'extras',
    'citadelClient', 'recognitionData', 'cacheSchema'
)
$script:CompatibilityComponentScopes = @{
    arcDPS = 'game'; bridge = 'game'; healing = 'game'; boon = 'game'; extras = 'game'
    citadelClient = 'install'; recognitionData = 'data'; cacheSchema = 'data'
}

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
    if (-not $uri.IsAbsoluteUri -or $uri.Scheme -cne 'https' -or $uri.Host -cne 'github.com' -or $uri.Port -ne 443) { return $false }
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

function Test-GW2CitadelManifestSignature {
    param(
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [Parameter(Mandatory = $true)][string]$SignaturePath,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath
    )

    try {
        if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $SignaturePath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $PublicKeyPath -PathType Leaf)) { return $false }
        if ((Get-FileHash -LiteralPath $PublicKeyPath -Algorithm SHA256).Hash -cne $script:GW2CitadelPreviewPublicKeySha256) { return $false }
        $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($PublicKeyPath)
        try {
            $ecdsa = [System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey($certificate)
            if (-not $ecdsa) { return $false }
            try {
                return $ecdsa.VerifyData(
                    [IO.File]::ReadAllBytes($ManifestPath),
                    [IO.File]::ReadAllBytes($SignaturePath),
                    [System.Security.Cryptography.HashAlgorithmName]::SHA256)
            }
            finally { $ecdsa.Dispose() }
        }
        finally { $certificate.Dispose() }
    }
    catch { return $false }
}

function Assert-GW2CitadelManifestSignature {
    param(
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [Parameter(Mandatory = $true)][string]$SignaturePath,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath
    )
    if (-not (Test-GW2CitadelManifestSignature -ManifestPath $ManifestPath -SignaturePath $SignaturePath -PublicKeyPath $PublicKeyPath)) {
        throw 'The compatibility manifest is unsigned, tampered, or not signed by the pinned preview release key.'
    }
}

function Get-GW2CitadelVerifiedManifest {
    param(
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [Parameter(Mandatory = $true)][string]$SignaturePath,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath
    )
    Assert-GW2CitadelManifestSignature -ManifestPath $ManifestPath -SignaturePath $SignaturePath -PublicKeyPath $PublicKeyPath
    $manifest = Read-GW2CitadelManifest -Path $ManifestPath
    $manifest | Add-Member -NotePropertyName '_verifiedManifestBytes' -NotePropertyValue ([IO.File]::ReadAllBytes($ManifestPath)) -Force
    $manifest | Add-Member -NotePropertyName '_verifiedSignatureBytes' -NotePropertyValue ([IO.File]::ReadAllBytes($SignaturePath)) -Force
    return $manifest
}

function Save-GW2CitadelVerifiedManifestSnapshot {
    param(
        [Parameter(Mandatory = $true)]$Manifest,
        [Parameter(Mandatory = $true)][string]$UpdaterRoot,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath
    )

    if (-not $Manifest._verifiedManifestBytes -or -not $Manifest._verifiedSignatureBytes) {
        throw 'Verified manifest evidence is unavailable for the pending update.'
    }
    $snapshotRoot = Join-Path $UpdaterRoot ('verified-manifests\' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $snapshotRoot -Force | Out-Null
    $manifestPath = Join-Path $snapshotRoot 'manifest.json'
    $signaturePath = "$manifestPath.sig"
    [IO.File]::WriteAllBytes($manifestPath, [byte[]]$Manifest._verifiedManifestBytes)
    [IO.File]::WriteAllBytes($signaturePath, [byte[]]$Manifest._verifiedSignatureBytes)
    Assert-GW2CitadelManifestSignature -ManifestPath $manifestPath -SignaturePath $signaturePath -PublicKeyPath $PublicKeyPath
    return [pscustomobject]@{ ManifestPath = $manifestPath; SignaturePath = $signaturePath }
}

function Test-GW2CitadelManifest {
    param([Parameter(Mandatory = $true)]$Manifest)

    try {
        if ($Manifest.repositoryOrigin -cne $script:GW2CitadelRepositoryOrigin) { return $false }
        if ($Manifest.manifestVersion -ne 1) { return $false }
        if ($Manifest.signature.algorithm -cne 'ECDSA_P256_SHA256') { return $false }
        if ($Manifest.signature.publicKeySha256 -cne $script:GW2CitadelPreviewPublicKeySha256) { return $false }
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
            if ($names.Count -ne $script:RequiredCompatibilityComponents.Count -or
                @($names | Select-Object -Unique).Count -ne $script:RequiredCompatibilityComponents.Count) { return $false }
            foreach ($required in $script:RequiredCompatibilityComponents) {
                if ($names -cnotcontains $required) { return $false }
            }
            $targets = @()
            foreach ($component in @($set.components)) {
                if (-not (Test-GW2CitadelSha256 -Value $component.sha256)) { return $false }
                if ([string]$component.scope -cne [string]$script:CompatibilityComponentScopes[$component.name]) { return $false }
                if (-not (Test-GW2CitadelManagedPath -RelativePath ([string]$component.relativePath))) { return $false }
                $targetKey = ([string]$component.scope + ':' + ([string]$component.relativePath).Replace('/', '\')).ToLowerInvariant()
                if ($targets -contains $targetKey) { return $false }
                $targets += $targetKey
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
    $names = @($components | ForEach-Object { $_.name })
    if ($components.Count -ne $script:RequiredCompatibilityComponents.Count -or
        @($names | Select-Object -Unique).Count -ne $script:RequiredCompatibilityComponents.Count) { return $false }
    foreach ($name in $names) {
        if ($script:RequiredCompatibilityComponents -cnotcontains $name) { return $false }
    }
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

function Read-GW2CitadelArcObservationState {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    try {
        $state = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
        if ($state.schemaVersion -ne 1 -or
            [string]::IsNullOrWhiteSpace([string]$state.version) -or
            [string]::IsNullOrWhiteSpace([string]$state.md5) -or
            -not (Test-GW2CitadelSha256 -Value ([string]$state.sha256)) -or
            @('Compatibility Pending', 'Staged', 'Installed') -cnotcontains [string]$state.status) { return $null }
        return $state
    }
    catch { return $null }
}

function Write-GW2CitadelArcObservationState {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Version,
        [Parameter(Mandatory = $true)][string]$Md5,
        [Parameter(Mandatory = $true)][string]$Sha256,
        [Parameter(Mandatory = $true)][ValidateSet('Compatibility Pending', 'Staged', 'Installed')][string]$Status
    )

    if ([string]::IsNullOrWhiteSpace($Version) -or [string]::IsNullOrWhiteSpace($Md5) -or -not (Test-GW2CitadelSha256 -Value $Sha256)) {
        throw 'ArcDPS observation state is incomplete or unverified.'
    }
    $directory = Split-Path -Parent ([IO.Path]::GetFullPath($Path))
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $incoming = Join-Path $directory ('.arc-state-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [ordered]@{
            schemaVersion = 1
            version = $Version
            md5 = $Md5
            sha256 = $Sha256
            status = $Status
            updatedUtc = [datetime]::UtcNow.ToString('o')
        } | ConvertTo-Json | Set-Content -LiteralPath $incoming -Encoding UTF8
        Move-Item -LiteralPath $incoming -Destination $Path -Force
    }
    finally {
        if (Test-Path -LiteralPath $incoming) { Remove-Item -LiteralPath $incoming -Force }
    }
    return Read-GW2CitadelArcObservationState -Path $Path
}

function Stage-GW2CitadelCompatibilitySet {
    param(
        [Parameter(Mandatory = $true)]$Set,
        [Parameter(Mandatory = $true)][hashtable]$SourcePaths,
        [string]$StagingRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'provider-staging'),
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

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

    $stagedEntries = @()
    foreach ($required in $script:RequiredCompatibilityComponents) {
        $extension = [IO.Path]::GetExtension([string]$SourcePaths[$required])
        $stagedEntries += [pscustomobject]@{ name = $required; stagedName = "$required$extension"; sha256 = $hashes[$required] }
    }
    $final = Join-Path $StagingRoot ([string]$Set.gameBuild)
    if (Test-Path -LiteralPath $final -PathType Container) {
        $existingChildren = @(Get-ChildItem -LiteralPath $final -Force)
        if ($existingChildren.Count -ne $script:RequiredCompatibilityComponents.Count -or
            @($existingChildren | Where-Object { $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) }).Count -gt 0) {
            throw 'The existing staged provider set is incomplete or unexpected.'
        }
        foreach ($entry in $stagedEntries) {
            $existing = Join-Path $final $entry.stagedName
            if (-not (Test-Path -LiteralPath $existing -PathType Leaf) -or
                (Get-FileHash -LiteralPath $existing -Algorithm SHA256).Hash -cne $entry.sha256) {
                throw 'The existing staged provider set failed SHA-256 validation.'
            }
        }
        return [pscustomobject]@{ Status = 'Staged'; Path = $final; GameBuild = $Set.gameBuild; Entries = $stagedEntries }
    }
    elseif (Test-Path -LiteralPath $final) {
        throw 'The provider staging destination exists but is not a directory.'
    }

    $incoming = Join-Path $StagingRoot ('.incoming-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $incoming -Force | Out-Null
    try {
        foreach ($entry in $stagedEntries) {
            $stagedPath = Join-Path $incoming $entry.stagedName
            $sourcePath = $SourcePaths[$entry.name]
            Copy-Item -LiteralPath $sourcePath -Destination $stagedPath
        }
        Move-Item -LiteralPath $incoming -Destination $final
        return [pscustomobject]@{ Status = 'Staged'; Path = $final; GameBuild = $Set.gameBuild; Entries = $stagedEntries }
    }
    finally {
        if (Test-Path -LiteralPath $incoming) { Remove-Item -LiteralPath $incoming -Recurse -Force }
    }
}

function Invoke-GW2CitadelCompatibilityOrchestration {
    param(
        [object[]]$CompatibilitySets = @(),
        [Parameter(Mandatory = $true)][string]$GameBuild,
        [Parameter(Mandatory = $true)][hashtable]$ComponentSourcePaths,
        [string]$StagingRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'provider-staging'),
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    $set = @($CompatibilitySets | Where-Object { $_.gameBuild -ceq $GameBuild }) | Select-Object -First 1
    if (-not $set) {
        return [pscustomobject]@{ Status = 'Compatibility Pending'; Path = $null }
    }
    foreach ($required in $script:RequiredCompatibilityComponents) {
        if (-not $ComponentSourcePaths.ContainsKey($required) -or -not (Test-Path -LiteralPath $ComponentSourcePaths[$required] -PathType Leaf)) {
            return [pscustomobject]@{ Status = 'Compatibility Pending'; Path = $null }
        }
    }
    try {
        return Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $ComponentSourcePaths -StagingRoot $StagingRoot -RunningProcessNames $RunningProcessNames
    }
    catch {
        if ($_.Exception.Message -match 'Compatibility Pending') {
            return [pscustomobject]@{ Status = 'Compatibility Pending'; Path = $null }
        }
        throw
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
    $rootWithoutSeparator = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $fullRoot = $rootWithoutSeparator + '\'
    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not $fullPath.StartsWith($fullRoot, [StringComparison]::OrdinalIgnoreCase)) { return $false }

    foreach ($candidate in @($rootWithoutSeparator, $fullPath)) {
        $cursor = $candidate
        while (-not [string]::IsNullOrWhiteSpace($cursor)) {
            if (Test-Path -LiteralPath $cursor) {
                try {
                    $item = Get-Item -LiteralPath $cursor -Force
                    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
                }
                catch { return $false }
            }
            $parent = Split-Path -Parent $cursor
            if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $cursor) { break }
            $cursor = $parent
        }
    }
    return $true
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

function Install-GW2CitadelProviderSet {
    param(
        [Parameter(Mandatory = $true)][object[]]$Entries,
        [string]$BackupRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'provider-backups'),
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelInstallAllowed -RunningProcessNames $RunningProcessNames
    if (@($Entries).Count -eq 0) { throw 'The provider install set is empty.' }
    foreach ($entry in @($Entries)) {
        if (-not (Test-Path -LiteralPath $entry.stagedPath -PathType Leaf) -or -not (Test-GW2CitadelSha256 -Value $entry.sha256)) {
            throw 'A staged provider entry is missing or has no valid SHA-256.'
        }
        if ((Get-FileHash -LiteralPath $entry.stagedPath -Algorithm SHA256).Hash -cne $entry.sha256) {
            throw 'A staged provider entry failed SHA-256 verification.'
        }
        if (-not (Test-GW2CitadelManagedPath -RelativePath ([IO.Path]::GetFileName([string]$entry.targetPath)))) {
            throw 'A provider target is an ArenaNet-owned or protected game file.'
        }
    }

    $backup = Join-Path $BackupRoot ((Get-Date -Format 'yyyyMMdd-HHmmss-fffffff') + '-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    $journal = @()
    try {
        foreach ($entry in @($Entries)) {
            $target = [IO.Path]::GetFullPath([string]$entry.targetPath)
            $targetDirectory = Split-Path -Parent $target
            New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null
            $existed = Test-Path -LiteralPath $target -PathType Leaf
            $backupPath = Join-Path $backup (([guid]::NewGuid().ToString('N')) + '-' + [IO.Path]::GetFileName($target))
            if ($existed) { Copy-Item -LiteralPath $target -Destination $backupPath }
            $journal += [pscustomobject]@{ Target = $target; Existed = $existed; Backup = $backupPath }
            Copy-Item -LiteralPath $entry.stagedPath -Destination $target -Force
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -cne $entry.sha256) {
                throw "Provider post-install verification failed: $target"
            }
        }
        return [pscustomobject]@{ Status = 'Installed'; BackupPath = $backup; Count = @($Entries).Count }
    }
    catch {
        for ($index = $journal.Count - 1; $index -ge 0; $index--) {
            $item = $journal[$index]
            if ($item.Existed -and (Test-Path -LiteralPath $item.Backup)) {
                Copy-Item -LiteralPath $item.Backup -Destination $item.Target -Force
            }
            elseif (-not $item.Existed -and (Test-Path -LiteralPath $item.Target)) {
                Remove-Item -LiteralPath $item.Target -Force
            }
        }
        throw
    }
}

function Assert-GW2CitadelPendingAuthorization {
    param(
        [Parameter(Mandatory = $true)]$Plan,
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)][string]$InstallRoot,
        [Parameter(Mandatory = $true)][string]$DataRoot,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath
    )

    if ([string]::IsNullOrWhiteSpace([string]$Plan.manifestPath) -or [string]::IsNullOrWhiteSpace([string]$Plan.signaturePath)) {
        throw 'The pending update has no signed-manifest authorization.'
    }
    $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $Plan.manifestPath -SignaturePath $Plan.signaturePath -PublicKeyPath $PublicKeyPath
    $manifestDirectory = Split-Path -Parent ([IO.Path]::GetFullPath([string]$Plan.manifestPath))
    $authorizationRoot = Split-Path -Parent $manifestDirectory
    if ([IO.Path]::GetFileName($authorizationRoot) -ieq 'verified-manifests') {
        $authorizationRoot = Split-Path -Parent $authorizationRoot
    }

    if ($Plan.packagePath) {
        if (-not (Test-GW2CitadelVersionNewer -Candidate ([string]$Plan.version) -Current $CurrentVersion)) {
            throw 'The pending package is not newer than the running Citadel version.'
        }
        if (-not (Test-GW2CitadelPathWithinRoot -Root $authorizationRoot -Path ([string]$Plan.packagePath))) {
            throw 'The pending package is outside its verified staging root.'
        }
        $artifact = @($manifest.release.artifacts | Where-Object {
            $_.name -ceq [IO.Path]::GetFileName([string]$Plan.packagePath) -and $_.sha256 -ceq [string]$Plan.packageSha256
        }) | Select-Object -First 1
        if (-not $artifact -or [string]$Plan.version -cne [string]$manifest.release.version) {
            throw 'The pending package is not authorized by the signed manifest.'
        }
    }

    $entries = @($Plan.providerEntries | Where-Object { $null -ne $_ })
    if ($entries.Count -gt 0) {
        if ($entries.Count -ne $script:RequiredCompatibilityComponents.Count -or
            @($entries.name | Select-Object -Unique).Count -ne $script:RequiredCompatibilityComponents.Count) {
            throw 'The pending provider plan is not an exact eight-component set.'
        }
        $set = @($manifest.compatibilitySets | Where-Object { $_.gameBuild -ceq [string]$Plan.gameBuild }) | Select-Object -First 1
        if (-not $set) { throw 'The pending provider plan has no signed compatibility authorization.' }
        if (-not $Plan.arcObservation -or
            [string]$Plan.arcObservation.sha256 -cne [string](@($set.components | Where-Object { $_.name -ceq 'arcDPS' }) | Select-Object -First 1).sha256) {
            throw 'The pending provider plan has no verified arcDPS observation.'
        }

        foreach ($required in $script:RequiredCompatibilityComponents) {
            $component = @($set.components | Where-Object { $_.name -ceq $required }) | Select-Object -First 1
            $entry = @($entries | Where-Object { $_.name -ceq $required }) | Select-Object -First 1
            if (-not $component -or -not $entry -or [string]$entry.sha256 -cne [string]$component.sha256) {
                throw 'A pending provider entry is not authorized by the signed compatibility set.'
            }
            $targetRoot = switch ([string]$component.scope) {
                'game' { [string]$Plan.gamePath }
                'install' { $InstallRoot }
                'data' { $DataRoot }
                default { $null }
            }
            if ([string]::IsNullOrWhiteSpace($targetRoot)) { throw 'A pending provider target root is unavailable.' }
            if ([string]$component.scope -ceq 'game') {
                $gameExecutable = Join-Path $targetRoot 'Gw2-64.exe'
                if (-not (Test-Path -LiteralPath $gameExecutable -PathType Leaf) -or (Get-GW2CitadelGameBuild -GamePath $targetRoot) -cne [string]$set.gameBuild) {
                    throw 'The pending provider game root/build no longer matches the signed compatibility set.'
                }
            }
            $expectedTarget = Join-Path $targetRoot ([string]$component.relativePath)
            if (-not (Test-GW2CitadelPathWithinRoot -Root $targetRoot -Path $expectedTarget) -or
                [IO.Path]::GetFullPath([string]$entry.targetPath) -ine [IO.Path]::GetFullPath($expectedTarget)) {
                throw 'A pending provider target escaped or differed from its signed scope.'
            }
            if (-not (Test-GW2CitadelPathWithinRoot -Root $authorizationRoot -Path ([string]$entry.stagedPath))) {
                throw 'A pending provider source is outside its verified staging root.'
            }
        }
    }
    elseif (-not $Plan.packagePath) {
        throw 'The signed pending plan contains no installable entries.'
    }
    return $manifest
}

function Get-GW2CitadelStagedPackageTargets {
    param(
        [Parameter(Mandatory = $true)][string]$PackagePath,
        [Parameter(Mandatory = $true)][string]$ExpectedPackageSha256,
        [Parameter(Mandatory = $true)][string]$InstallRoot,
        [string]$DataRoot
    )

    if (-not (Test-GW2CitadelSha256 -Value $ExpectedPackageSha256) -or
        (Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash -cne $ExpectedPackageSha256) {
        throw 'The coordinated package failed pre-install SHA-256 verification.'
    }
    $inspectionRoot = Join-Path ([IO.Path]::GetTempPath()) ('gw2citadel-package-inspection-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $inspectionRoot | Out-Null
    try {
        Expand-Archive -LiteralPath $PackagePath -DestinationPath $inspectionRoot
        $manifestPath = Join-Path $inspectionRoot 'preview-files.sha256.json'
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw 'The coordinated package file manifest is missing.' }
        $fileManifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        if (-not (Test-GW2CitadelPackageFiles -ExtractedRoot $inspectionRoot -FileManifest $fileManifest)) {
            throw 'The coordinated package failed extracted file verification.'
        }
        $targets = @()
        foreach ($file in @($fileManifest.files)) {
            $target = Join-Path $InstallRoot $file.path
            if (-not (Test-GW2CitadelPathWithinRoot -Root $InstallRoot -Path $target)) { throw 'A coordinated package target escaped the install root.' }
            $targets += [IO.Path]::GetFullPath($target)
        }
        if ($DataRoot -and $fileManifest.cacheSchema) {
            $cacheSchemaTarget = Join-Path $DataRoot 'marker-cache\cache-schema.json'
            if (-not (Test-GW2CitadelPathWithinRoot -Root $DataRoot -Path $cacheSchemaTarget)) { throw 'The coordinated cache schema target escaped the data root.' }
            $targets += [IO.Path]::GetFullPath($cacheSchemaTarget)
            foreach ($relative in @($fileManifest.cacheSchema.disposablePaths)) {
                $cacheTarget = Join-Path $DataRoot ([string]$relative)
                if (-not (Test-GW2CitadelPathWithinRoot -Root $DataRoot -Path $cacheTarget)) { throw 'A coordinated disposable cache target escaped the data root.' }
                $targets += [IO.Path]::GetFullPath($cacheTarget)
            }
        }
        return $targets
    }
    finally {
        if (Test-Path -LiteralPath $inspectionRoot) { Remove-Item -LiteralPath $inspectionRoot -Recurse -Force }
    }
}

function New-GW2CitadelCoordinatedInstallJournal {
    param(
        [Parameter(Mandatory = $true)][object[]]$Targets,
        [Parameter(Mandatory = $true)][string]$BackupRoot
    )

    $backup = Join-Path $BackupRoot ('coordinated-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fffffff') + '-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    $seen = @{}
    $journal = @()
    foreach ($candidate in @($Targets)) {
        $target = [IO.Path]::GetFullPath([string]$candidate)
        $key = $target.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $existed = Test-Path -LiteralPath $target
        $isDirectory = $existed -and (Test-Path -LiteralPath $target -PathType Container)
        $backupPath = Join-Path $backup ([guid]::NewGuid().ToString('N'))
        if ($existed) {
            if ($isDirectory) { Copy-Item -LiteralPath $target -Destination $backupPath -Recurse }
            else { Copy-Item -LiteralPath $target -Destination $backupPath }
        }
        $journal += [pscustomobject]@{ Target = $target; Existed = $existed; IsDirectory = $isDirectory; Backup = $backupPath }
    }
    return [pscustomobject]@{ BackupPath = $backup; Entries = $journal }
}

function Restore-GW2CitadelCoordinatedInstallJournal {
    param([Parameter(Mandatory = $true)]$Journal)

    $errors = @()
    $entries = @($Journal.Entries)
    for ($index = $entries.Count - 1; $index -ge 0; $index--) {
        $item = $entries[$index]
        try {
            if (Test-Path -LiteralPath $item.Target) {
                Remove-Item -LiteralPath $item.Target -Recurse -Force
            }
            if ($item.Existed -and (Test-Path -LiteralPath $item.Backup)) {
                New-Item -ItemType Directory -Path (Split-Path -Parent $item.Target) -Force | Out-Null
                if ($item.IsDirectory) { Copy-Item -LiteralPath $item.Backup -Destination $item.Target -Recurse }
                else { Copy-Item -LiteralPath $item.Backup -Destination $item.Target }
            }
        }
        catch { $errors += $_.Exception.Message }
    }
    return $errors
}

function Install-GW2CitadelPendingUpdate {
    param(
        [Parameter(Mandatory = $true)][string]$PendingPlanPath,
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)][string]$InstallRoot,
        [string]$BackupRoot = (Join-Path (Get-GW2CitadelUpdaterRoot) 'backups'),
        [string]$DataRoot = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'GW2Citadel'),
        [string]$PublicKeyPath = (Join-Path $script:GW2CitadelScriptRoot 'trust\visible-marker-preview-signing-public.cer'),
        [string[]]$RunningProcessNames = (Get-GW2CitadelRunningProcessNames)
    )

    Assert-GW2CitadelInstallAllowed -RunningProcessNames $RunningProcessNames
    if (-not (Test-Path -LiteralPath $PendingPlanPath -PathType Leaf)) {
        return [pscustomobject]@{ Status = 'No pending update' }
    }
    $plan = Get-Content -LiteralPath $PendingPlanPath -Raw | ConvertFrom-Json
    Assert-GW2CitadelPendingAuthorization -Plan $plan -CurrentVersion $CurrentVersion -InstallRoot $InstallRoot -DataRoot $DataRoot -PublicKeyPath $PublicKeyPath | Out-Null
    $packageResult = $null
    $providerResult = $null
    $providerEntries = @($plan.providerEntries | Where-Object { $null -ne $_ })
    $targets = @($providerEntries | ForEach-Object { $_.targetPath })
    if ($plan.packagePath) {
        $targets += @(Get-GW2CitadelStagedPackageTargets -PackagePath $plan.packagePath -ExpectedPackageSha256 $plan.packageSha256 -InstallRoot $InstallRoot -DataRoot $DataRoot)
    }
    $journal = New-GW2CitadelCoordinatedInstallJournal -Targets $targets -BackupRoot $BackupRoot
    try {
        if ($plan.packagePath) {
            $packageResult = Install-GW2CitadelStagedPackage -PackagePath $plan.packagePath -ExpectedPackageSha256 $plan.packageSha256 -InstallRoot $InstallRoot -BackupRoot (Join-Path $BackupRoot 'package-transactions') -DataRoot $DataRoot -RunningProcessNames $RunningProcessNames
        }
        if ($providerEntries.Count -gt 0) {
            $providerResult = Install-GW2CitadelProviderSet -Entries $providerEntries -BackupRoot (Join-Path $BackupRoot 'provider-transactions') -RunningProcessNames $RunningProcessNames
        }
        if ($plan.arcObservation) {
            $statePath = Join-Path (Split-Path -Parent ([IO.Path]::GetFullPath($PendingPlanPath))) 'arc-observation-state.json'
            Write-GW2CitadelArcObservationState -Path $statePath -Version $plan.arcObservation.version -Md5 $plan.arcObservation.md5 -Sha256 $plan.arcObservation.sha256 -Status 'Installed' | Out-Null
        }
    }
    catch {
        $installError = $_.Exception
        $rollbackErrors = @(Restore-GW2CitadelCoordinatedInstallJournal -Journal $journal)
        if ($rollbackErrors.Count -gt 0) {
            throw "Coordinated update failed and rollback was incomplete: $($rollbackErrors -join '; '). Original error: $($installError.Message)"
        }
        throw $installError
    }
    Remove-Item -LiteralPath $PendingPlanPath -Force
    return [pscustomobject]@{
        Status = 'Installed'
        Package = $packageResult
        Providers = $providerResult
    }
}

function Get-GW2CitadelVerifiedRemoteManifest {
    param(
        [Parameter(Mandatory = $true)][string]$FeedUrl,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath,
        [Parameter(Mandatory = $true)][string]$WorkRoot,
        [scriptblock]$DownloadAction
    )

    if (-not (Test-GW2CitadelRepositoryUrl -Url $FeedUrl)) { throw 'The signed update feed is outside the fixed repository.' }
    if (-not $DownloadAction) {
        $DownloadAction = { param($uri, $destination) Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $destination }
    }
    New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
    $manifestTemp = Join-Path $WorkRoot ('.manifest-' + [guid]::NewGuid().ToString('N') + '.json')
    $signatureTemp = "$manifestTemp.sig"
    try {
        & $DownloadAction $FeedUrl $manifestTemp
        & $DownloadAction "$FeedUrl.sig" $signatureTemp
        return Get-GW2CitadelVerifiedManifest -ManifestPath $manifestTemp -SignaturePath $signatureTemp -PublicKeyPath $PublicKeyPath
    }
    finally {
        if (Test-Path -LiteralPath $manifestTemp) { Remove-Item -LiteralPath $manifestTemp -Force }
        if (Test-Path -LiteralPath $signatureTemp) { Remove-Item -LiteralPath $signatureTemp -Force }
    }
}

function Invoke-GW2CitadelProductionUpdateCheck {
    param(
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [string]$ManifestPath,
        [string]$SignaturePath,
        [Parameter(Mandatory = $true)][string]$PublicKeyPath,
        [string]$UpdaterRoot = (Get-GW2CitadelUpdaterRoot),
        [string]$GameBuild = '',
        [string]$GamePath,
        [string]$InstallRoot = $script:GW2CitadelScriptRoot,
        [string]$DataRoot = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'GW2Citadel'),
        [AllowNull()][string]$InstalledArcVersion = $null,
        [AllowNull()][string]$InstalledArcMd5 = $null,
        [hashtable]$ComponentSourcePaths = @{},
        [scriptblock]$ManifestDownloadAction,
        [scriptblock]$PackageDownloadAction,
        [scriptblock]$MetadataAction,
        [scriptblock]$ArcDownloadAction
    )

    $lock = Enter-GW2CitadelUpdateLock -LockPath (Join-Path $UpdaterRoot 'production-check.lock')
    if (-not $lock) { return [pscustomobject]@{ PackageStatus = 'Already checking'; ProviderStatus = 'Already checking' } }
    try {
        if ($ManifestPath -and $SignaturePath) {
            $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $ManifestPath -SignaturePath $SignaturePath -PublicKeyPath $PublicKeyPath
        }
        else {
            $feed = "$script:GW2CitadelRepositoryOrigin/releases/latest/download/GW2Citadel-visible-marker-preview.json"
            $manifest = Get-GW2CitadelVerifiedRemoteManifest -FeedUrl $feed -PublicKeyPath $PublicKeyPath -WorkRoot $UpdaterRoot -DownloadAction $ManifestDownloadAction
        }

        $arcStatePath = Join-Path $UpdaterRoot 'arc-observation-state.json'
        $arcState = Read-GW2CitadelArcObservationState -Path $arcStatePath
        $lastArcVersion = if ($PSBoundParameters.ContainsKey('InstalledArcVersion')) { [string]$InstalledArcVersion } elseif ($arcState) { [string]$arcState.version } else { '' }
        $lastArcMd5 = if ($PSBoundParameters.ContainsKey('InstalledArcMd5')) { [string]$InstalledArcMd5 } elseif ($arcState) { [string]$arcState.md5 } else { '' }

        $package = Stage-GW2CitadelPackage -CurrentVersion $CurrentVersion -Release $manifest.release -StagingRoot (Join-Path $UpdaterRoot 'staging') -DownloadAction $PackageDownloadAction
        $pendingPlan = Join-Path $UpdaterRoot 'pending-update.json'
        $manifestSnapshot = $null
        if ($package.Status -ceq 'Staged') {
            $manifestSnapshot = Save-GW2CitadelVerifiedManifestSnapshot -Manifest $manifest -UpdaterRoot $UpdaterRoot -PublicKeyPath $PublicKeyPath
            [ordered]@{
                version = $package.Version
                packagePath = $package.PackagePath
                packageSha256 = $package.Sha256
                manifestPath = $manifestSnapshot.ManifestPath
                signaturePath = $manifestSnapshot.SignaturePath
                gameBuild = $GameBuild
                gamePath = $GamePath
                providerEntries = @()
            } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $pendingPlan -Encoding UTF8
        }

        if (-not $MetadataAction) { $MetadataAction = { Get-DeltaConnectedArcDpsMetadata } }
        $metadata = & $MetadataAction
        $updateFound = $lastArcVersion -cne $metadata.Version -or $lastArcMd5 -cne $metadata.Md5
        if (-not $updateFound) {
            if ($arcState -and $arcState.status -ceq 'Compatibility Pending') {
                $approvedNow = @($manifest.compatibilitySets | Where-Object {
                    $_.gameBuild -ceq $GameBuild -and
                    @($_.components | Where-Object { $_.name -ceq 'arcDPS' -and $_.sha256 -ceq $arcState.sha256 }).Count -eq 1
                }).Count -gt 0
                if (-not $approvedNow) {
                    return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'arcDPS update found - compatibility pending'; PendingPlanPath = $pendingPlan }
                }
                $updateFound = $true
            }
            elseif ($arcState -and $arcState.status -ceq 'Staged') {
                if (Test-Path -LiteralPath $pendingPlan -PathType Leaf) {
                    return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'Verified for staging'; PendingPlanPath = $pendingPlan }
                }
                $updateFound = $true
            }
            else {
                return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'Current'; PendingPlanPath = $pendingPlan }
            }
        }

        if (-not $ArcDownloadAction) {
            $ArcDownloadAction = { param($uri, $destination) Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $destination }
        }
        $observedDirectory = Join-Path $UpdaterRoot 'observed'
        New-Item -ItemType Directory -Path $observedDirectory -Force | Out-Null
        $arcPath = Join-Path $observedDirectory ('arcdps-' + [guid]::NewGuid().ToString('N') + '.dll')
        try {
            & $ArcDownloadAction $script:ArcDpsDownloadUrl $arcPath
            if (-not (Test-Path -LiteralPath $arcPath -PathType Leaf)) { throw 'The official arcDPS verification download produced no file.' }
            $arcHash = (Get-FileHash -LiteralPath $arcPath -Algorithm SHA256).Hash
            $sets = @($manifest.compatibilitySets | Where-Object {
                $_.gameBuild -ceq $GameBuild -and
                @($_.components | Where-Object { $_.name -ceq 'arcDPS' -and $_.sha256 -ceq $arcHash }).Count -eq 1
            })
            if ($sets.Count -eq 0) {
                Write-GW2CitadelArcObservationState -Path $arcStatePath -Version $metadata.Version -Md5 $metadata.Md5 -Sha256 $arcHash -Status 'Compatibility Pending' | Out-Null
                return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'arcDPS update found - compatibility pending'; PendingPlanPath = $pendingPlan }
            }

            $sources = @{}
            foreach ($key in $ComponentSourcePaths.Keys) { $sources[$key] = $ComponentSourcePaths[$key] }
            $sources.arcDPS = $arcPath
            $set = $sets[0]
            foreach ($component in @($set.components)) {
                if ($sources.ContainsKey($component.name) -or -not $component.relativePath) { continue }
                $base = switch ([string]$component.scope) {
                    'game' { $GamePath }
                    'install' { $InstallRoot }
                    'data' { $DataRoot }
                    default { $null }
                }
                if ($base) { $sources[$component.name] = Join-Path $base $component.relativePath }
            }
            $provider = Invoke-GW2CitadelCompatibilityOrchestration -CompatibilitySets @($set) -GameBuild $GameBuild -ComponentSourcePaths $sources -StagingRoot (Join-Path $UpdaterRoot 'provider-staging')
            if ($provider.Status -cne 'Staged') {
                Write-GW2CitadelArcObservationState -Path $arcStatePath -Version $metadata.Version -Md5 $metadata.Md5 -Sha256 $arcHash -Status 'Compatibility Pending' | Out-Null
                return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'arcDPS update found - compatibility pending'; PendingPlanPath = $pendingPlan }
            }
            $providerEntries = @()
            foreach ($stagedEntry in @($provider.Entries)) {
                $component = @($set.components | Where-Object { $_.name -ceq $stagedEntry.name }) | Select-Object -First 1
                if (-not $component -or -not $component.relativePath) { continue }
                $targetBase = switch ([string]$component.scope) {
                    'game' { $GamePath }
                    'install' { $InstallRoot }
                    'data' { $DataRoot }
                    default { $null }
                }
                if (-not $targetBase) { continue }
                $providerEntries += [ordered]@{
                    name = $stagedEntry.name
                    stagedPath = (Join-Path $provider.Path $stagedEntry.stagedName)
                    targetPath = (Join-Path $targetBase $component.relativePath)
                    sha256 = $stagedEntry.sha256
                }
            }
            if ($providerEntries.Count -ne $script:RequiredCompatibilityComponents.Count) {
                return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'arcDPS update found - compatibility pending'; PendingPlanPath = $pendingPlan }
            }
            $pending = if ($package.Status -ceq 'Staged' -and (Test-Path -LiteralPath $pendingPlan -PathType Leaf)) {
                Get-Content -LiteralPath $pendingPlan -Raw | ConvertFrom-Json
            }
            else {
                if (-not $manifestSnapshot) {
                    $manifestSnapshot = Save-GW2CitadelVerifiedManifestSnapshot -Manifest $manifest -UpdaterRoot $UpdaterRoot -PublicKeyPath $PublicKeyPath
                }
                [pscustomobject]@{
                    version = $manifest.release.version
                    packagePath = $null
                    packageSha256 = $null
                    manifestPath = $manifestSnapshot.ManifestPath
                    signaturePath = $manifestSnapshot.SignaturePath
                    gameBuild = $GameBuild
                    gamePath = $GamePath
                    providerEntries = @()
                }
            }
            $pending.providerEntries = $providerEntries
            $pending | Add-Member -NotePropertyName arcObservation -NotePropertyValue ([pscustomobject]@{
                version = [string]$metadata.Version
                md5 = [string]$metadata.Md5
                sha256 = $arcHash
                status = 'Staged'
            }) -Force
            $pending | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $pendingPlan -Encoding UTF8
            Write-GW2CitadelArcObservationState -Path $arcStatePath -Version $metadata.Version -Md5 $metadata.Md5 -Sha256 $arcHash -Status 'Staged' | Out-Null
            return [pscustomobject]@{ PackageStatus = $package.Status; ProviderStatus = 'Verified for staging'; ProviderStage = $provider.Path; PendingPlanPath = $pendingPlan }
        }
        finally {
            if (Test-Path -LiteralPath $arcPath) { Remove-Item -LiteralPath $arcPath -Force }
        }
    }
    finally { $lock.Dispose() }
}

function Invoke-GW2CitadelUpdateCheck {
    param(
        [Parameter(Mandatory = $true)][string]$CurrentVersion,
        [Parameter(Mandatory = $true)][string]$FeedUrl,
        [string]$UpdaterRoot = (Get-GW2CitadelUpdaterRoot),
        [Parameter(Mandatory = $true)][string]$PublicKeyPath,
        [scriptblock]$DownloadAction
    )

    if (-not (Test-GW2CitadelRepositoryUrl -Url $FeedUrl)) { throw 'The update feed is outside the fixed repository.' }
    $lock = Enter-GW2CitadelUpdateLock -LockPath (Join-Path $UpdaterRoot 'update-check.lock')
    if (-not $lock) { return [pscustomobject]@{ Status = 'Already checking' } }
    try {
        New-Item -ItemType Directory -Path $UpdaterRoot -Force | Out-Null
        $remoteManifest = Get-GW2CitadelVerifiedRemoteManifest -FeedUrl $FeedUrl -PublicKeyPath $PublicKeyPath -WorkRoot $UpdaterRoot -DownloadAction $DownloadAction
        return Stage-GW2CitadelPackage -CurrentVersion $CurrentVersion -Release $remoteManifest.release -StagingRoot (Join-Path $UpdaterRoot 'staging')
    }
    finally { $lock.Dispose() }
}

function Start-GW2CitadelUpdateScheduler {
    param(
        [Parameter(Mandatory = $true)][scriptblock]$CheckAction,
        [int]$MaximumChecks = 0,
        [scriptblock]$WaitAction,
        [scriptblock]$ClockAction
    )

    if (-not $WaitAction) { $WaitAction = { param($duration) Start-Sleep -Seconds ([int]$duration.TotalSeconds) } }
    if (-not $ClockAction) { $ClockAction = { [datetimeoffset]::UtcNow } }
    $started = & $ClockAction
    $count = 0
    $nextTick = 1
    while ($MaximumChecks -eq 0 -or $count -lt $MaximumChecks) {
        & $CheckAction
        $count++
        if ($MaximumChecks -ne 0 -and $count -ge $MaximumChecks) { break }

        $now = & $ClockAction
        $due = $started.AddTicks($script:GW2CitadelUpdateInterval.Ticks * $nextTick)
        while ($due -le $now) {
            $nextTick++
            $due = $started.AddTicks($script:GW2CitadelUpdateInterval.Ticks * $nextTick)
        }
        & $WaitAction ($due - $now)
        $nextTick++
    }
}

function Wait-GW2CitadelClosedInstallWindow {
    param(
        [int]$ProcessId = 0,
        [timespan]$Timeout = ([timespan]::FromHours(6))
    )

    $deadline = [datetime]::UtcNow.Add($Timeout)
    if ($ProcessId -gt 0) {
        $application = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if ($application) {
            $remaining = [int][Math]::Max(0, ($deadline - [datetime]::UtcNow).TotalMilliseconds)
            if (-not $application.WaitForExit($remaining)) { throw 'Timed out waiting for GW2Citadel to close.' }
        }
    }
    while (Get-GW2CitadelRunningProcessNames) {
        if ([datetime]::UtcNow -ge $deadline) { throw 'Timed out waiting for the Guild Wars 2 launcher, game, and GW2Citadel to close.' }
        Start-Sleep -Seconds 2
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
    if ($OnlyCheck) { return }
    if ($RestoreBackup) {
        Assert-GW2CitadelRepairAllowed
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

    if ($bridgeHealthy -and $configHealthy) { return }
    Assert-GW2CitadelRepairAllowed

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
    if ($RunProductionUpdateCheck) {
        $resolvedGamePath = Find-Gw2Path $GamePath
        $gameBuild = if ($resolvedGamePath) { Get-GW2CitadelGameBuild -GamePath $resolvedGamePath } else { '' }
        $arguments = @{
            CurrentVersion = $CurrentVersion
            PublicKeyPath = $PublicKeyPath
            UpdaterRoot = (Get-GW2CitadelUpdaterRoot)
            GameBuild = [string]$gameBuild
            GamePath = $resolvedGamePath
            InstallRoot = $InstallRoot
        }
        if ($ManifestPath -and $SignaturePath -and (Test-Path -LiteralPath $ManifestPath -PathType Leaf) -and (Test-Path -LiteralPath $SignaturePath -PathType Leaf)) {
            $arguments.ManifestPath = $ManifestPath
            $arguments.SignaturePath = $SignaturePath
        }
        Invoke-GW2CitadelProductionUpdateCheck @arguments | Format-List | Out-Host
    }
    elseif ($InstallPendingUpdate) {
        if ([string]::IsNullOrWhiteSpace($PendingPlanPath)) { $PendingPlanPath = Join-Path (Get-GW2CitadelUpdaterRoot) 'pending-update.json' }
        if (Test-Path -LiteralPath $PendingPlanPath -PathType Leaf) {
            Wait-GW2CitadelClosedInstallWindow -ProcessId $WaitForProcessId
            Install-GW2CitadelPendingUpdate -PendingPlanPath $PendingPlanPath -CurrentVersion $CurrentVersion -InstallRoot $InstallRoot | Format-List | Out-Host
        }
    }
    elseif ($RunUpdateScheduler) {
        Start-GW2CitadelUpdateScheduler -MaximumChecks $MaximumUpdateChecks -CheckAction {
            try {
                $resolvedGamePath = Find-Gw2Path $GamePath
                $gameBuild = if ($resolvedGamePath) { Get-GW2CitadelGameBuild -GamePath $resolvedGamePath } else { '' }
                $arguments = @{
                    CurrentVersion = $CurrentVersion
                    PublicKeyPath = $PublicKeyPath
                    UpdaterRoot = (Get-GW2CitadelUpdaterRoot)
                    GameBuild = [string]$gameBuild
                    GamePath = $resolvedGamePath
                    InstallRoot = $InstallRoot
                }
                if ($ManifestPath -and $SignaturePath -and (Test-Path -LiteralPath $ManifestPath -PathType Leaf) -and (Test-Path -LiteralPath $SignaturePath -PathType Leaf)) {
                    $arguments.ManifestPath = $ManifestPath
                    $arguments.SignaturePath = $SignaturePath
                }
                Invoke-GW2CitadelProductionUpdateCheck @arguments | Format-List | Out-Host
            }
            catch { Write-Warning $_.Exception.Message }
        }
    }
    else {
        Invoke-GW2CitadelBridgeSelfRepair -RequestedGamePath $GamePath -OnlyCheck:$CheckOnly -RestoreBackup:$Restore
    }
}
