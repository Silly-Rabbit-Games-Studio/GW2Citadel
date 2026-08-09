$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$repairScript = Join-Path $repoRoot 'GW2Citadel-Self-Repair.ps1'
$knownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$knownBridgePayload = Join-Path $repoRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix\arcdps_bridge.dll'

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

    It 'runs one immediate check and waits exactly twenty minutes before the next' {
        $script:checkCount = 0
        $script:waits = @()
        Start-GW2CitadelUpdateScheduler -MaximumChecks 2 -CheckAction { $script:checkCount++ } -WaitAction { param($duration) $script:waits += $duration }

        $script:checkCount | Should Be 2
        $script:waits.Count | Should Be 1
        $script:waits[0] | Should Be ([timespan]::FromMinutes(20))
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
        [ordered]@{ schemaVersion = 1; files = $files } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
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
}

Describe 'Game and bridge safety boundaries' {
    It 'never treats ArenaNet game executables data or package files as managed targets' {
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2-64.exe') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2.dat') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'ArenaNet.pkg') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'GW2Citadel.dll') | Should Be $true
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
