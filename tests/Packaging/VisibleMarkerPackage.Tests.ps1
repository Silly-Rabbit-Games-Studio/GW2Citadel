$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$repairScript = Join-Path $repoRoot 'GW2Citadel-Self-Repair.ps1'
$knownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$knownBridgePayload = Join-Path $repoRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix\arcdps_bridge.dll'
$publicSigningKeyPath = Join-Path $repoRoot 'trust\visible-marker-preview-signing-public.cer'

. $repairScript -LibraryMode
$previewManifestPath = Join-Path $repoRoot 'artifacts\manifests\GW2Citadel-visible-marker-preview.json'

function New-CompleteCompatibilitySet {
    param([string]$ArcHash = ('A' * 64))

    [pscustomobject]@{
        gameBuild = '1.2.3.4'
        components = @(
            [pscustomobject]@{ name = 'arcDPS'; sha256 = $ArcHash }
            [pscustomobject]@{ name = 'bridge'; sha256 = $knownBridgeHash }
            [pscustomobject]@{ name = 'healing'; sha256 = ('B' * 64) }
            [pscustomobject]@{ name = 'boon'; sha256 = ('C' * 64) }
            [pscustomobject]@{ name = 'extras'; sha256 = ('D' * 64) }
            [pscustomobject]@{ name = 'citadelClient'; sha256 = ('E' * 64) }
            [pscustomobject]@{ name = 'recognitionData'; sha256 = ('F' * 64) }
            [pscustomobject]@{ name = 'cacheSchema'; sha256 = ('0' * 64) }
        )
    }
}

Describe 'Visible marker preview manifest trust boundary' {
    It 'loads as a library from an arbitrary caller directory' {
        $command = ". '$repairScript' -LibraryMode; if (-not (Get-Command Test-GW2CitadelManifest -ErrorAction SilentlyContinue)) { exit 9 }"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $command

        $LASTEXITCODE | Should Be 0
    }

    It 'accepts only the fixed GameForge Collective repository and 64-character artifact hashes' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $true
        $manifest.repositoryOrigin | Should Be 'https://github.com/gameforgecollective/GW2Citadel'
        foreach ($artifact in $manifest.release.artifacts) {
            $artifact.sha256 | Should Match '^[A-Fa-f0-9]{64}$'
        }
    }

    It 'rejects arbitrary update URL replacement' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $manifest.release.downloadUrl = 'https://example.invalid/owned.zip'

        { Assert-GW2CitadelManifest -Manifest $manifest } | Should Throw
    }

    It 'rejects a GitHub lookalike origin and malformed hashes' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $manifest.repositoryOrigin = 'https://github.com.evil.invalid/gameforgecollective/GW2Citadel'
        $manifest.release.artifacts[0].sha256 = 'abc'

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $false
    }

    It 'rejects nonstandard HTTPS ports even on the exact GitHub host and path' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $manifest.updateFeedUrl = 'https://github.com:444/gameforgecollective/GW2Citadel/releases/latest/download/manifest.json'

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $false
        (Test-GW2CitadelRepositoryUrl -Url 'https://github.com:444/gameforgecollective/GW2Citadel/releases') | Should Be $false
    }

    It 'verifies the detached signature with the pinned preview public key and rejects tampering' {
        $signaturePath = "$previewManifestPath.sig"
        (Test-GW2CitadelManifestSignature -ManifestPath $previewManifestPath -SignaturePath $signaturePath -PublicKeyPath $publicSigningKeyPath) | Should Be $true

        $tampered = Join-Path $TestDrive 'tampered-manifest.json'
        [IO.File]::WriteAllBytes($tampered, [IO.File]::ReadAllBytes($previewManifestPath) + [byte[]](32))
        { Assert-GW2CitadelManifestSignature -ManifestPath $tampered -SignaturePath $signaturePath -PublicKeyPath $publicSigningKeyPath } | Should Throw
        { Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath (Join-Path $TestDrive 'missing.sig') -PublicKeyPath $publicSigningKeyPath } | Should Throw
    }

    It 'accepts only safe manifest-defined target scopes and relative paths for all eight components' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $set = New-CompleteCompatibilitySet
        $targets = @{
            arcDPS = @('game', 'd3d11.dll'); bridge = @('game', 'arcdps_bridge.dll')
            healing = @('game', 'bin64\healing.dll'); boon = @('game', 'bin64\boon.dll')
            extras = @('game', 'bin64\extras.dll'); citadelClient = @('install', 'GW2Citadel.dll')
            recognitionData = @('data', 'marker-cache\recognition\approved.bin'); cacheSchema = @('data', 'marker-cache\cache-schema.json')
        }
        foreach ($component in $set.components) {
            $component | Add-Member -NotePropertyName scope -NotePropertyValue $targets[$component.name][0]
            $component | Add-Member -NotePropertyName relativePath -NotePropertyValue $targets[$component.name][1]
        }
        $manifest.compatibilitySets = @($set)
        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $true

        ($set.components | Where-Object name -eq 'healing').relativePath = '..\outside.dll'
        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $false
    }

    It 'matches the local preview ZIP digest and validates every extracted package file' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $artifact = @($manifest.release.artifacts | Where-Object { $_.name -like '*.zip' }) | Select-Object -First 1
        $archive = Join-Path $repoRoot $artifact.localPath
        $extract = Join-Path $TestDrive 'preview-extract'

        (Test-Path -LiteralPath $archive -PathType Leaf) | Should Be $true
        (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash | Should Be $artifact.sha256
        Expand-Archive -LiteralPath $archive -DestinationPath $extract
        $fileManifest = Get-Content -LiteralPath (Join-Path $extract 'preview-files.sha256.json') -Raw | ConvertFrom-Json
        (Test-GW2CitadelPackageFiles -ExtractedRoot $extract -FileManifest $fileManifest) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $extract 'GW2Citadel.exe') -PathType Leaf) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $extract 'GW2Citadel-Self-Repair.ps1') -PathType Leaf) | Should Be $true
    }
}

Describe 'Updater scheduler and staging' {
    It 'checks at startup and schedules the next check exactly twenty minutes later' {
        $now = [datetimeoffset]'2026-08-09T12:00:00-05:00'
        $schedule = New-GW2CitadelUpdateSchedule -Now $now

        $schedule.StartupCheckDue | Should Be $true
        $schedule.Interval | Should Be ([timespan]::FromMinutes(20))
        $schedule.NextCheck | Should Be $now.AddMinutes(20)
    }

    It 'uses a real single-flight lock so overlapping checks cannot start' {
        $lockPath = Join-Path $TestDrive 'update.lock'
        $first = Enter-GW2CitadelUpdateLock -LockPath $lockPath
        try {
            $second = Enter-GW2CitadelUpdateLock -LockPath $lockPath
            $second | Should BeNullOrEmpty
        }
        finally {
            if ($first) { $first.Dispose() }
        }
    }

    It 'anchors scheduler starts to twenty-minute boundaries rather than check completion' {
        $script:checkCount = 0
        $script:waits = @()
        $script:clockValues = @(
            [datetimeoffset]'2026-08-09T12:00:00Z',
            [datetimeoffset]'2026-08-09T12:07:00Z',
            [datetimeoffset]'2026-08-09T12:20:00Z'
        )
        Start-GW2CitadelUpdateScheduler -MaximumChecks 2 -CheckAction { $script:checkCount++ } -WaitAction { param($duration) $script:waits += $duration } -ClockAction {
            $value = $script:clockValues[0]
            $script:clockValues = @($script:clockValues | Select-Object -Skip 1)
            return $value
        }

        $script:checkCount | Should Be 2
        $script:waits.Count | Should Be 1
        $script:waits[0] | Should Be ([timespan]::FromMinutes(13))
    }

    It 'stages only a newer package whose SHA-256 matches' {
        $source = Join-Path $TestDrive 'preview.zip'
        [IO.File]::WriteAllBytes($source, [byte[]](1, 3, 3, 7))
        $sha = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        $release = [pscustomobject]@{
            version = '0.2.0-preview.4'
            downloadUrl = 'https://github.com/gameforgecollective/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
            artifacts = @([pscustomobject]@{ name = 'GW2Citadel-preview.zip'; sha256 = $sha })
        }
        $download = { param($uri, $destination) Copy-Item -LiteralPath $source -Destination $destination }

        $result = Stage-GW2CitadelPackage -CurrentVersion '0.2.0-preview.3' -Release $release -StagingRoot (Join-Path $TestDrive 'stage') -DownloadAction $download

        $result.Status | Should Be 'Staged'
        (Test-Path -LiteralPath $result.PackagePath) | Should Be $true
        (Get-FileHash -LiteralPath $result.PackagePath -Algorithm SHA256).Hash | Should Be $sha
    }

    It 'does not stage the current or an older version' {
        $release = [pscustomobject]@{
            version = '0.2.0-preview.3'
            downloadUrl = 'https://github.com/gameforgecollective/GW2Citadel/releases/download/v0.2.0-preview.3/GW2Citadel-preview.zip'
            artifacts = @([pscustomobject]@{ name = 'GW2Citadel-preview.zip'; sha256 = ('A' * 64) })
        }

        $result = Stage-GW2CitadelPackage -CurrentVersion '0.2.0-preview.3' -Release $release -StagingRoot (Join-Path $TestDrive 'stage-same') -DownloadAction { throw 'must not download' }

        $result.Status | Should Be 'Current'
        (Test-Path -LiteralPath (Join-Path $TestDrive 'stage-same')) | Should Be $false
    }

    It 'leaves installation and prior staging untouched on network failure' {
        $install = Join-Path $TestDrive 'install-network'
        $stage = Join-Path $TestDrive 'stage-network'
        New-Item -ItemType Directory -Path $install, $stage | Out-Null
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Value 'current'
        Set-Content -LiteralPath (Join-Path $stage 'keep.txt') -Value 'prior'
        $before = (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash
        $release = [pscustomobject]@{
            version = '0.2.0-preview.4'
            downloadUrl = 'https://github.com/gameforgecollective/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
            artifacts = @([pscustomobject]@{ name = 'GW2Citadel-preview.zip'; sha256 = ('A' * 64) })
        }

        { Stage-GW2CitadelPackage -CurrentVersion '0.2.0-preview.3' -Release $release -StagingRoot $stage -DownloadAction { throw 'offline' } } | Should Throw

        (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash | Should Be $before
        (Get-Content -LiteralPath (Join-Path $stage 'keep.txt') -Raw).Trim() | Should Be 'prior'
    }

    It 'removes a partial download after hash failure without touching installation' {
        $source = Join-Path $TestDrive 'bad.zip'
        [IO.File]::WriteAllBytes($source, [byte[]](9, 9, 9))
        $install = Join-Path $TestDrive 'install-hash'
        $stage = Join-Path $TestDrive 'stage-hash'
        New-Item -ItemType Directory -Path $install | Out-Null
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Value 'current'
        $before = (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash
        $release = [pscustomobject]@{
            version = '0.2.0-preview.4'
            downloadUrl = 'https://github.com/gameforgecollective/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
            artifacts = @([pscustomobject]@{ name = 'GW2Citadel-preview.zip'; sha256 = ('A' * 64) })
        }
        $download = { param($uri, $destination) Copy-Item -LiteralPath $source -Destination $destination }

        { Stage-GW2CitadelPackage -CurrentVersion '0.2.0-preview.3' -Release $release -StagingRoot $stage -DownloadAction $download } | Should Throw

        (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash | Should Be $before
        (Get-ChildItem -LiteralPath $stage -File -ErrorAction SilentlyContinue).Count | Should Be 0
    }

    It 'refuses install while Guild Wars 2 or GW2Citadel is active' {
        { Assert-GW2CitadelInstallAllowed -RunningProcessNames @('Gw2-64') } | Should Throw
        { Assert-GW2CitadelInstallAllowed -RunningProcessNames @('GW2Citadel') } | Should Throw
        { Assert-GW2CitadelInstallAllowed -RunningProcessNames @() } | Should Not Throw
    }

    It 'installs an extracted hash-verified package with a recoverable backup and cache repair' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $artifact = $manifest.release.artifacts[0]
        $archive = Join-Path $repoRoot $artifact.localPath
        $install = Join-Path $TestDrive 'preview-install'
        $backupRoot = Join-Path $TestDrive 'preview-backups'
        $dataRoot = Join-Path $TestDrive 'preview-data'
        New-Item -ItemType Directory -Path $install, (Join-Path $dataRoot 'marker-cache\recognition') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $install 'README.md') -Value 'old readme'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Value '{"schemaVersion":0}'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Value 'old cache'

        $result = Install-GW2CitadelStagedPackage -PackagePath $archive -ExpectedPackageSha256 $artifact.sha256 -InstallRoot $install -BackupRoot $backupRoot -DataRoot $dataRoot -RunningProcessNames @()

        $result.Status | Should Be 'Installed'
        (Test-Path -LiteralPath (Join-Path $install 'GW2Citadel.exe') -PathType Leaf) | Should Be $true
        (Get-Content -LiteralPath (Join-Path $result.BackupPath 'README.md') -Raw).Trim() | Should Be 'old readme'
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 1
        (Test-Path -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin')) | Should Be $false
    }

    It 'rolls back earlier files when a later replacement cannot be written' {
        $payload = Join-Path $TestDrive 'rollback-payload'
        $install = Join-Path $TestDrive 'rollback-install'
        New-Item -ItemType Directory -Path $payload, $install -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new dll'
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.exe') -Value 'new exe'
        $files = @(
            [ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash },
            [ordered]@{ path = 'GW2Citadel.exe'; sha256 = (Get-FileHash -LiteralPath (Join-Path $payload 'GW2Citadel.exe') -Algorithm SHA256).Hash }
        )
        [ordered]@{ schemaVersion = 1; files = $files; cacheSchema = [ordered]@{ version = 1; disposablePaths = @('marker-cache\recognition', 'marker-cache\frames') } } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $TestDrive 'rollback.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive
        $archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Value 'old dll'
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.exe') -Value 'old exe'
        $oldDllHash = (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash
        $locked = [IO.File]::Open((Join-Path $install 'GW2Citadel.exe'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        try {
            { Install-GW2CitadelStagedPackage -PackagePath $archive -ExpectedPackageSha256 $archiveHash -InstallRoot $install -BackupRoot (Join-Path $TestDrive 'rollback-backups') -RunningProcessNames @() } | Should Throw
        }
        finally { $locked.Dispose() }

        (Get-FileHash -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Algorithm SHA256).Hash | Should Be $oldDllHash
    }

    It 'installs a pending Citadel plan only in a closed-process window' {
        $manifest = Read-GW2CitadelManifest -Path $previewManifestPath
        $artifact = $manifest.release.artifacts[0]
        $archive = Join-Path $repoRoot $artifact.localPath
        $plan = Join-Path $TestDrive 'pending-update.json'
        [ordered]@{
            packagePath = $archive
            packageSha256 = $artifact.sha256
            version = $manifest.release.version
        } | ConvertTo-Json | Set-Content -LiteralPath $plan -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-refused') -BackupRoot (Join-Path $TestDrive 'pending-refused-backup') -RunningProcessNames @('GW2Citadel') } | Should Throw
        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-unsigned') -BackupRoot (Join-Path $TestDrive 'pending-unsigned-backup') -RunningProcessNames @() } | Should Throw
        [ordered]@{
            packagePath = $archive
            packageSha256 = $artifact.sha256
            version = $manifest.release.version
            manifestPath = $previewManifestPath
            signaturePath = "$previewManifestPath.sig"
            providerEntries = @()
        } | ConvertTo-Json | Set-Content -LiteralPath $plan -Encoding UTF8
        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion $manifest.release.version -InstallRoot (Join-Path $TestDrive 'pending-downgrade') -DataRoot (Join-Path $TestDrive 'pending-data') -RunningProcessNames @() } | Should Throw
        $result = Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-install') -BackupRoot (Join-Path $TestDrive 'pending-backup') -DataRoot (Join-Path $TestDrive 'pending-data') -RunningProcessNames @()

        $result.Status | Should Be 'Installed'
        (Test-Path -LiteralPath $plan) | Should Be $false
    }

    It 'rejects provider entries that are not authorized by the signed pending manifest' {
        $staged = Join-Path $TestDrive 'unauthorized-provider.dll'
        $target = Join-Path $TestDrive 'unauthorized-target.dll'
        Set-Content -LiteralPath $staged -Value 'not in signed manifest'
        $plan = Join-Path $TestDrive 'unauthorized-provider-plan.json'
        [ordered]@{
            version = '0.2.0-preview.5'
            packagePath = $null
            packageSha256 = $null
            manifestPath = $previewManifestPath
            signaturePath = "$previewManifestPath.sig"
            gameBuild = '1.2.3.4'
            gamePath = (Join-Path $TestDrive 'fake-game')
            providerEntries = @([ordered]@{ name = 'bridge'; stagedPath = $staged; targetPath = $target; sha256 = (Get-FileHash $staged -Algorithm SHA256).Hash })
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $plan -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.5' -InstallRoot (Join-Path $TestDrive 'pending-auth-install') -DataRoot (Join-Path $TestDrive 'pending-auth-data') -RunningProcessNames @() } | Should Throw
        (Test-Path -LiteralPath $target) | Should Be $false
    }

    It 'rolls back provider DLL replacements when any later provider write fails' {
        $staged = Join-Path $TestDrive 'provider-staged'
        $targets = Join-Path $TestDrive 'provider-targets'
        New-Item -ItemType Directory -Path $staged, $targets -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $staged 'bridge.dll') -Value 'new bridge'
        Set-Content -LiteralPath (Join-Path $staged 'healing.dll') -Value 'new healing'
        Set-Content -LiteralPath (Join-Path $targets 'bridge.dll') -Value 'old bridge'
        Set-Content -LiteralPath (Join-Path $targets 'healing.dll') -Value 'old healing'
        $oldBridge = (Get-FileHash -LiteralPath (Join-Path $targets 'bridge.dll') -Algorithm SHA256).Hash
        $entries = @(
            [pscustomobject]@{ stagedPath = (Join-Path $staged 'bridge.dll'); targetPath = (Join-Path $targets 'bridge.dll'); sha256 = (Get-FileHash -LiteralPath (Join-Path $staged 'bridge.dll') -Algorithm SHA256).Hash },
            [pscustomobject]@{ stagedPath = (Join-Path $staged 'healing.dll'); targetPath = (Join-Path $targets 'healing.dll'); sha256 = (Get-FileHash -LiteralPath (Join-Path $staged 'healing.dll') -Algorithm SHA256).Hash }
        )
        $locked = [IO.File]::Open((Join-Path $targets 'healing.dll'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        try {
            { Install-GW2CitadelProviderSet -Entries $entries -BackupRoot (Join-Path $TestDrive 'provider-backups') -RunningProcessNames @() } | Should Throw
        }
        finally { $locked.Dispose() }

        (Get-FileHash -LiteralPath (Join-Path $targets 'bridge.dll') -Algorithm SHA256).Hash | Should Be $oldBridge
    }

    It 'rolls back app and provider files together and keeps a failed pending plan retryable' {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $payload = Join-Path $TestDrive 'combined-payload'
        $install = Join-Path $TestDrive 'combined-install'
        $providers = Join-Path $TestDrive 'combined-providers'
        $stagedProviders = Join-Path $TestDrive 'combined-staged-providers'
        New-Item -ItemType Directory -Path $payload, $install, $providers, $stagedProviders -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new application'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{ schemaVersion = 1; files = $files } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $TestDrive 'combined.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Value 'old application'
        Set-Content -LiteralPath (Join-Path $providers 'bridge.dll') -Value 'old bridge'
        Set-Content -LiteralPath (Join-Path $providers 'healing.dll') -Value 'old healing'
        Set-Content -LiteralPath (Join-Path $stagedProviders 'bridge.dll') -Value 'new bridge'
        Set-Content -LiteralPath (Join-Path $stagedProviders 'healing.dll') -Value 'new healing'
        $entries = @(
            [ordered]@{ name = 'bridge'; stagedPath = (Join-Path $stagedProviders 'bridge.dll'); targetPath = (Join-Path $providers 'bridge.dll'); sha256 = (Get-FileHash (Join-Path $stagedProviders 'bridge.dll') -Algorithm SHA256).Hash },
            [ordered]@{ name = 'healing'; stagedPath = (Join-Path $stagedProviders 'healing.dll'); targetPath = (Join-Path $providers 'healing.dll'); sha256 = (Get-FileHash (Join-Path $stagedProviders 'healing.dll') -Algorithm SHA256).Hash }
        )
        $planPath = Join-Path $TestDrive 'combined-pending.json'
        [ordered]@{
            version = '0.2.0-preview.5'; packagePath = $archive; packageSha256 = (Get-FileHash $archive -Algorithm SHA256).Hash
            manifestPath = 'test'; signaturePath = 'test'; providerEntries = $entries
            arcObservation = [ordered]@{ version = 'observed-version'; md5 = 'observed-md5'; sha256 = ('A' * 64); status = 'Staged' }
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8

        $dataRoot = Join-Path $TestDrive 'combined-data'
        New-Item -ItemType Directory -Path (Join-Path $dataRoot 'marker-cache\recognition') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Value '{"schemaVersion":0}'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Value 'old cache'

        $locked = [IO.File]::Open((Join-Path $providers 'healing.dll'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        try {
            { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -BackupRoot (Join-Path $TestDrive 'combined-backups') -DataRoot $dataRoot -RunningProcessNames @() } | Should Throw
        }
        finally { $locked.Dispose() }

        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'old application'
        (Get-Content -LiteralPath (Join-Path $providers 'bridge.dll') -Raw).Trim() | Should Be 'old bridge'
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 0
        (Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Raw).Trim() | Should Be 'old cache'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $TestDrive 'arc-observation-state.json')) | Should Be $false

        $retry = Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -BackupRoot (Join-Path $TestDrive 'combined-retry-backups') -DataRoot $dataRoot -RunningProcessNames @()
        $retry.Status | Should Be 'Installed'
        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'new application'
        (Get-Content -LiteralPath (Join-Path $providers 'bridge.dll') -Raw).Trim() | Should Be 'new bridge'
        (Test-Path -LiteralPath $planPath) | Should Be $false
        $installedState = Get-Content -LiteralPath (Join-Path $TestDrive 'arc-observation-state.json') -Raw | ConvertFrom-Json
        $installedState.status | Should Be 'Installed'
        $installedState.sha256 | Should Be ('A' * 64)
    }

    It 'restores cache schema and disposable cache when failure happens after package cache repair' {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        Mock Install-GW2CitadelProviderSet { throw 'injected provider failure after package install' }
        $payload = Join-Path $TestDrive 'cache-rollback-payload'
        $install = Join-Path $TestDrive 'cache-rollback-install'
        $dataRoot = Join-Path $TestDrive 'cache-rollback-data'
        $stagedProvider = Join-Path $TestDrive 'cache-rollback-provider.dll'
        New-Item -ItemType Directory -Path $payload, $install, (Join-Path $dataRoot 'marker-cache\recognition') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new application'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{ schemaVersion = 1; files = $files; cacheSchema = [ordered]@{ version = 1; disposablePaths = @('marker-cache\recognition') } } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $TestDrive 'cache-rollback.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive
        Set-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Value 'old application'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Value '{"schemaVersion":0}'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Value 'old cache'
        Set-Content -LiteralPath $stagedProvider -Value 'new provider'
        $planPath = Join-Path $TestDrive 'cache-rollback-pending.json'
        [ordered]@{
            version = '0.2.0-preview.5'; packagePath = $archive; packageSha256 = (Get-FileHash $archive -Algorithm SHA256).Hash
            manifestPath = 'test'; signaturePath = 'test'; providerEntries = @([ordered]@{ name = 'bridge'; stagedPath = $stagedProvider; targetPath = (Join-Path $TestDrive 'cache-rollback-target.dll'); sha256 = (Get-FileHash $stagedProvider -Algorithm SHA256).Hash })
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -BackupRoot (Join-Path $TestDrive 'cache-rollback-backups') -DataRoot $dataRoot -RunningProcessNames @() } | Should Throw

        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'old application'
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 0
        (Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Raw).Trim() | Should Be 'old cache'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
    }
}

Describe 'arcDPS and provider compatibility gate' {
    It 'detects a changed official version or MD5 but never treats MD5 as authorization' {
        $byVersion = Get-ArcDpsCompatibilityStatus -InstalledVersion '2026-08-01' -ObservedVersion '2026-08-09' -InstalledMd5 'old' -ObservedMd5 'old' -ObservedSha256 ('A' * 64) -CompatibilitySets @()
        $byMd5 = Get-ArcDpsCompatibilityStatus -InstalledVersion '2026-08-09' -ObservedVersion '2026-08-09' -InstalledMd5 'old' -ObservedMd5 'new' -ObservedSha256 ('A' * 64) -CompatibilitySets @()

        $byVersion.UpdateFound | Should Be $true
        $byMd5.UpdateFound | Should Be $true
        $byVersion.CanStage | Should Be $false
        $byMd5.CanStage | Should Be $false
        $byMd5.Status | Should Be 'arcDPS update found - compatibility pending'
    }

    It 'keeps an unlisted SHA-256 compatibility pending' {
        $set = New-CompleteCompatibilitySet -ArcHash ('E' * 64)

        $result = Get-ArcDpsCompatibilityStatus -InstalledVersion 'old' -ObservedVersion 'new' -InstalledMd5 'old' -ObservedMd5 'new' -ObservedSha256 ('A' * 64) -CompatibilitySets @($set)

        $result.CanStage | Should Be $false
        $result.Status | Should Be 'arcDPS update found - compatibility pending'
    }

    It 'requires exact SHA-256 values for arcDPS bridge healing boon and Extras before staging' {
        $set = New-CompleteCompatibilitySet
        $observed = @{
            arcDPS = ('A' * 64)
            bridge = $knownBridgeHash
            healing = ('B' * 64)
            boon = ('C' * 64)
            extras = ('D' * 64)
            citadelClient = ('E' * 64)
            recognitionData = ('F' * 64)
            cacheSchema = ('0' * 64)
        }

        (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $observed) | Should Be $true
        $observed.extras = ('E' * 64)
        (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $observed) | Should Be $false
    }

    It 'rejects duplicate or extra entries instead of accepting more than the exact eight components' {
        $set = New-CompleteCompatibilitySet
        $observed = @{
            arcDPS = ('A' * 64); bridge = $knownBridgeHash; healing = ('B' * 64); boon = ('C' * 64)
            extras = ('D' * 64); citadelClient = ('E' * 64); recognitionData = ('F' * 64); cacheSchema = ('0' * 64)
        }
        $set.components += [pscustomobject]@{ name = 'bridge'; sha256 = $knownBridgeHash }
        (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $observed) | Should Be $false

        $set = New-CompleteCompatibilitySet
        $set.components += [pscustomobject]@{ name = 'unknownProvider'; sha256 = ('9' * 64) }
        (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $observed) | Should Be $false
    }

    It 'does not stage when an exact arcDPS entry lacks any provider in the set' {
        $set = New-CompleteCompatibilitySet
        $set.components = @($set.components | Where-Object { $_.name -ne 'healing' })

        $result = Get-ArcDpsCompatibilityStatus -InstalledVersion 'old' -ObservedVersion 'new' -InstalledMd5 'old' -ObservedMd5 'new' -ObservedSha256 ('A' * 64) -CompatibilitySets @($set)

        $result.CanStage | Should Be $false
        $result.Status | Should Be 'arcDPS update found - compatibility pending'
    }

    It 'rejects a provider-only set without the Citadel client recognition data and cache schema' {
        $set = New-CompleteCompatibilitySet
        $set.components = @($set.components | Where-Object { $_.name -notin @('citadelClient', 'recognitionData', 'cacheSchema') })
        $observed = @{
            arcDPS = ('A' * 64); bridge = $knownBridgeHash; healing = ('B' * 64); boon = ('C' * 64); extras = ('D' * 64)
        }

        (Test-GW2CitadelCompatibilitySet -Set $set -ObservedHashes $observed) | Should Be $false
    }

    It 'allows staging only when the full observed compatibility set matches' {
        $set = New-CompleteCompatibilitySet
        $observed = @{
            arcDPS = ('A' * 64)
            bridge = $knownBridgeHash
            healing = ('B' * 64)
            boon = ('C' * 64)
            extras = ('D' * 64)
            citadelClient = ('E' * 64)
            recognitionData = ('F' * 64)
            cacheSchema = ('0' * 64)
        }

        $result = Get-ArcDpsCompatibilityStatus -InstalledVersion 'old' -ObservedVersion 'new' -InstalledMd5 'old' -ObservedMd5 'new' -ObservedSha256 ('A' * 64) -CompatibilitySets @($set) -ObservedComponentHashes $observed

        $result.CanStage | Should Be $true
        $result.Status | Should Be 'Verified for staging'
    }

    It 'runs the production eight-component hash orchestration and stages the exact set' {
        $sourceRoot = Join-Path $TestDrive 'orchestration-sources'
        New-Item -ItemType Directory -Path $sourceRoot -Force | Out-Null
        $sources = @{}
        $components = @()
        foreach ($name in @('arcDPS', 'bridge', 'healing', 'boon', 'extras', 'citadelClient', 'recognitionData', 'cacheSchema')) {
            $path = Join-Path $sourceRoot "$name.bin"
            Set-Content -LiteralPath $path -Value "verified-$name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        }
        $set = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $components }

        $result = Invoke-GW2CitadelCompatibilityOrchestration -CompatibilitySets @($set) -GameBuild '1.2.3.4' -ComponentSourcePaths $sources -StagingRoot (Join-Path $TestDrive 'orchestrated-stage') -RunningProcessNames @()

        $result.Status | Should Be 'Staged'
        (Get-ChildItem -LiteralPath $result.Path -File).Count | Should Be 8
    }

    It 'treats an identical already-staged eight-component directory as idempotent' {
        $sourceRoot = Join-Path $TestDrive 'idempotent-sources'
        New-Item -ItemType Directory -Path $sourceRoot -Force | Out-Null
        $sources = @{}
        $components = @()
        foreach ($name in @('arcDPS', 'bridge', 'healing', 'boon', 'extras', 'citadelClient', 'recognitionData', 'cacheSchema')) {
            $path = Join-Path $sourceRoot "$name.bin"
            Set-Content -LiteralPath $path -Value "verified-$name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        }
        $set = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $components }
        $stage = Join-Path $TestDrive 'idempotent-stage'

        $first = Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @()
        $second = Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @()

        $second.Status | Should Be 'Staged'
        $second.Path | Should Be $first.Path
        (Get-ChildItem -LiteralPath $second.Path -File).Count | Should Be 8
    }

    It 'rejects non-file children in an otherwise matching staged directory' {
        $sourceRoot = Join-Path $TestDrive 'strict-idempotent-sources'
        New-Item -ItemType Directory -Path $sourceRoot -Force | Out-Null
        $sources = @{}
        $components = @()
        foreach ($name in @('arcDPS', 'bridge', 'healing', 'boon', 'extras', 'citadelClient', 'recognitionData', 'cacheSchema')) {
            $path = Join-Path $sourceRoot "$name.bin"
            Set-Content -LiteralPath $path -Value "verified-$name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        }
        $set = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $components }
        $stage = Join-Path $TestDrive 'strict-idempotent-stage'
        $first = Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @()
        New-Item -ItemType Directory -Path (Join-Path $first.Path 'unexpected') | Out-Null

        { Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @() } | Should Throw
    }

    It 'executes the signed production check path and leaves unlisted provider builds pending' {
        $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath
        $arc = Join-Path $TestDrive 'observed-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'unlisted arc build'

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $manifest.installedVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $TestDrive 'production-check') -GameBuild '1.2.3.4' -InstalledArcVersion 'old' -InstalledArcMd5 'old' -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $arc -Destination $destination }

        $result.ProviderStatus | Should Be 'arcDPS update found - compatibility pending'
        $result.PackageStatus | Should Be 'Current'
    }

    It 'uses the remote signed feed by default and polls official change metadata in production' {
        $script:feedRequests = @()
        $script:metadataCalls = 0
        $feed = 'https://github.com/gameforgecollective/GW2Citadel/releases/latest/download/GW2Citadel-visible-marker-preview.json'
        $downloadManifest = {
            param($uri, $destination)
            $script:feedRequests += $uri
            if ($uri -like '*.sig') { Copy-Item -LiteralPath "$previewManifestPath.sig" -Destination $destination }
            else { Copy-Item -LiteralPath $previewManifestPath -Destination $destination }
        }

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $TestDrive 'remote-production-check') -InstalledArcVersion 'official-version' -InstalledArcMd5 'official-md5' -ManifestDownloadAction $downloadManifest -MetadataAction { $script:metadataCalls++; [pscustomobject]@{ Version = 'official-version'; Md5 = 'official-md5' } }

        $result.PackageStatus | Should Be 'Current'
        $result.ProviderStatus | Should Be 'Current'
        $script:feedRequests | Should Be @($feed, "$feed.sig")
        $script:metadataCalls | Should Be 1
    }

    It 'persists verified arcDPS observation state and real defaults avoid repeat DLL downloads' {
        $updaterRoot = Join-Path $TestDrive 'durable-arc-state'
        $arc = Join-Path $TestDrive 'durable-observed-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'durable observed build'
        $arcHash = (Get-FileHash $arc -Algorithm SHA256).Hash
        $script:arcDownloads = 0
        $metadata = { [pscustomobject]@{ Version = '2026-08-09'; Md5 = 'observed-md5' } }
        $downloadArc = { param($uri, $destination) $script:arcDownloads++; Copy-Item -LiteralPath $arc -Destination $destination }

        $first = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction $metadata -ArcDownloadAction $downloadArc
        $second = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction $metadata -ArcDownloadAction $downloadArc

        $first.ProviderStatus | Should Be 'arcDPS update found - compatibility pending'
        $second.ProviderStatus | Should Be 'arcDPS update found - compatibility pending'
        $script:arcDownloads | Should Be 1
        $state = Get-Content -LiteralPath (Join-Path $updaterRoot 'arc-observation-state.json') -Raw | ConvertFrom-Json
        $state.version | Should Be '2026-08-09'
        $state.md5 | Should Be 'observed-md5'
        $state.sha256 | Should Be $arcHash
        $state.status | Should Be 'Compatibility Pending'
    }

    It 'does not persist arcDPS state when the verification download fails' {
        $updaterRoot = Join-Path $TestDrive 'failed-arc-state'
        { Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new-md5' } } -ArcDownloadAction { throw 'download failed' } } | Should Throw

        (Test-Path -LiteralPath (Join-Path $updaterRoot 'arc-observation-state.json')) | Should Be $false
    }

    It 'carries signed-manifest authorization into the production post-close package plan' {
        $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath
        $packageSource = Join-Path $repoRoot $manifest.release.artifacts[0].localPath
        $arc = Join-Path $TestDrive 'pending-observed-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'still unlisted'
        $updaterRoot = Join-Path $TestDrive 'authorized-production-check'

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.4' -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -InstallRoot (Join-Path $TestDrive 'authorized-install') -InstalledArcVersion 'old' -InstalledArcMd5 'old' -PackageDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $packageSource -Destination $destination } -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $arc -Destination $destination }

        $result.PackageStatus | Should Be 'Staged'
        $plan = Get-Content -LiteralPath $result.PendingPlanPath -Raw | ConvertFrom-Json
        (Test-Path -LiteralPath $plan.manifestPath -PathType Leaf) | Should Be $true
        (Test-Path -LiteralPath $plan.signaturePath -PathType Leaf) | Should Be $true
        { Assert-GW2CitadelPendingAuthorization -Plan $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'authorized-install') -DataRoot (Join-Path $TestDrive 'authorized-data') -PublicKeyPath $publicSigningKeyPath } | Should Not Throw
    }
}

Describe 'Game and bridge safety boundaries' {
    It 'never treats ArenaNet game executables data or package files as managed targets' {
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2-64.exe') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2.dat') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'ArenaNet.pkg') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'GW2Citadel.dll') | Should Be $true
    }

    It 'rejects a lexical child path that escapes its trusted root through a junction' {
        $root = Join-Path $TestDrive 'trusted-root'
        $outside = Join-Path $TestDrive 'outside-root'
        New-Item -ItemType Directory -Path $root, $outside -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $outside 'payload.dll') -Value 'outside'
        $junction = Join-Path $root 'linked'
        New-Item -ItemType Junction -Path $junction -Target $outside | Out-Null

        (Test-GW2CitadelPathWithinRoot -Root $root -Path (Join-Path $junction 'payload.dll')) | Should Be $false
    }

    It 'pauses add-on installation after a game-build change while launcher or game is active' {
        $launcher = Get-GW2CitadelGameBuildStatus -PreviousBuild '1.2.3.4' -CurrentBuild '1.2.3.5' -RunningProcessNames @('ArenaNet')
        $game = Get-GW2CitadelGameBuildStatus -PreviousBuild '1.2.3.4' -CurrentBuild '1.2.3.5' -RunningProcessNames @('Gw2-64')
        $closed = Get-GW2CitadelGameBuildStatus -PreviousBuild '1.2.3.4' -CurrentBuild '1.2.3.5' -RunningProcessNames @()

        $launcher.CanInstallAddons | Should Be $false
        $game.CanInstallAddons | Should Be $false
        $closed.CanInstallAddons | Should Be $true
    }

    It 'refuses bridge repair while Guild Wars 2 is running' {
        { Assert-GW2CitadelRepairAllowed -RunningProcessNames @('Gw2-64') } | Should Throw
        { Assert-GW2CitadelRepairAllowed -RunningProcessNames @() } | Should Not Throw
    }

    It 'backs up and restores a bridge byte-for-byte' {
        $gamePath = Join-Path $TestDrive 'game'
        New-Item -ItemType Directory -Path $gamePath | Out-Null
        $bridge = Join-Path $gamePath 'arcdps_bridge.dll'
        [IO.File]::WriteAllBytes($bridge, [byte[]](7, 1, 4, 2))
        $originalHash = (Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash

        $repair = Install-GW2CitadelBridgeRepair -GamePath $gamePath -PayloadPath $knownBridgePayload -ExpectedSha256 $knownBridgeHash -RunningProcessNames @()
        (Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash | Should Be $knownBridgeHash
        Restore-GW2CitadelBridgeBackup -GamePath $gamePath -BackupPath $repair.BackupPath -RunningProcessNames @()

        (Get-FileHash -LiteralPath $bridge -Algorithm SHA256).Hash | Should Be $originalHash
    }

    It 'executes CLI restore even when the currently installed bridge is healthy' {
        $gamePath = Join-Path $TestDrive 'healthy-restore-game'
        New-Item -ItemType Directory -Path $gamePath | Out-Null
        Set-Content -LiteralPath (Join-Path $gamePath 'Gw2-64.exe') -Value 'test executable marker'
        Copy-Item -LiteralPath $knownBridgePayload -Destination (Join-Path $gamePath 'arcdps_bridge.dll')
        Set-Content -LiteralPath (Join-Path $gamePath 'arcdps_bridge.ini') -Value "enabled = true`narcDPS = true`nextras = true"
        $backup = Join-Path $gamePath 'arcdps_bridge.dll.gw2citadel-backup-20260809-000000-0000000'
        [IO.File]::WriteAllBytes($backup, [byte[]](2, 0, 2, 6))
        $backupHash = (Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash

        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $repairScript -Restore -GamePath $gamePath

        $LASTEXITCODE | Should Be 0
        (Get-FileHash -LiteralPath (Join-Path $gamePath 'arcdps_bridge.dll') -Algorithm SHA256).Hash | Should Be $backupHash
    }

    It 'repairs a mismatched disposable marker-cache schema without touching outside files' {
        $dataRoot = Join-Path $TestDrive 'local-data'
        $cacheRoot = Join-Path $dataRoot 'marker-cache'
        $outside = Join-Path $dataRoot 'settings.json'
        New-Item -ItemType Directory -Path (Join-Path $cacheRoot 'recognition') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $cacheRoot 'cache-schema.json') -Value '{"schemaVersion":0}'
        Set-Content -LiteralPath (Join-Path $cacheRoot 'recognition\old.bin') -Value 'old cache'
        Set-Content -LiteralPath $outside -Value 'keep'

        $result = Repair-GW2CitadelCacheSchema -DataRoot $dataRoot -ExpectedVersion 1 -DisposableRelativePaths @('marker-cache\recognition')

        $result.Rebuilt | Should Be $true
        ((Get-Content -LiteralPath (Join-Path $cacheRoot 'cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 1
        (Test-Path -LiteralPath (Join-Path $cacheRoot 'recognition\old.bin')) | Should Be $false
        (Get-Content -LiteralPath $outside -Raw).Trim() | Should Be 'keep'
    }
}
