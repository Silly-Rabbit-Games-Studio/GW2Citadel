$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$repairScript = Join-Path $repoRoot 'GW2Citadel-Self-Repair.ps1'
$knownBridgeHash = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
$knownBridgePayload = Join-Path $repoRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix\arcdps_bridge.dll'
$publicSigningKeyPath = Join-Path $repoRoot 'trust\visible-marker-preview-signing-public.cer'

. $repairScript -LibraryMode
$previewManifestPath = Join-Path $repoRoot 'artifacts\manifests\GW2Citadel-visible-marker-preview.json'
$patcher2ManifestPath = Join-Path $repoRoot 'artifacts\manifests\GW2Citadel-patcher2-preview.json'
$currentPreviewVersion = (Get-Content -LiteralPath $previewManifestPath -Raw | ConvertFrom-Json).installedVersion

# The checked-in signed preview manifests still name the original owner
# (gameforgecollective) and their preview ZIPs were never committed. Re-signing
# them needs the private preview key, so tests that run the real signed feed
# are skipped until the manifests are re-signed for the studio repository.
$LegacySignedPreviewUnavailable = ((Get-Content -LiteralPath $previewManifestPath -Raw | ConvertFrom-Json).repositoryOrigin -cne 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel')

function New-TestStudioManifest {
    param([Parameter(Mandatory = $true)][string]$Path)

    # Policy tests use independent in-memory objects. The original signed bytes
    # are retained for testing the pinned key and rejection of the former owner.
    $oldOrigin = 'https://github.com/gameforgecollective/GW2Citadel'
    $studioOrigin = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
    $text = Get-Content -LiteralPath $Path -Raw
    return ($text.Replace($oldOrigin, $studioOrigin) | ConvertFrom-Json)
}

function Copy-TestSignedCheckoutManifest {
    param([Parameter(Mandatory = $true)][string]$Path, [Parameter(Mandatory = $true)][string]$DestinationRoot)

    $copy = Join-Path $DestinationRoot ([IO.Path]::GetFileName($Path))
    Copy-Item -LiteralPath $Path -Destination $copy
    Copy-Item -LiteralPath "$Path.sig" -Destination "$copy.sig"
    if (-not (Test-GW2CitadelManifestSignature $copy "$copy.sig" $publicSigningKeyPath)) {
        # The historical Windows build signed UTF-8 with BOM and CRLF. Git
        # stores its text blobs with LF. Reproduce that checkout in TestDrive.
        $source = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
        if ($source.repositoryOrigin -cne 'https://github.com/gameforgecollective/GW2Citadel') {
            throw 'The current studio fixture signature is invalid.'
        }
        $utf8Bom = [Text.UTF8Encoding]::new($true, $true)
        $text = [IO.File]::ReadAllText($Path, $utf8Bom)
        [IO.File]::WriteAllText($copy, $text.Replace("`r`n", "`n").Replace("`n", "`r`n"), $utf8Bom)
    }
    Assert-GW2CitadelManifestSignature $copy "$copy.sig" $publicSigningKeyPath
    return $copy
}

Describe 'Studio package manifest fixtures' -Tag PublisherPolicy {
    It 'accepts both studio manifest formats with canonical download and feed URLs' {
        $release = New-TestStudioManifest -Path $previewManifestPath
        $assets = New-TestStudioManifest -Path $patcher2ManifestPath
        (Test-GW2CitadelManifest -Manifest $release) | Should Be $true
        (Test-GW2CitadelPatcher2Manifest -Manifest $assets) | Should Be $true
    }

    It 'verifies the original signature and independently checks its signed publisher' {
        foreach ($path in @($previewManifestPath, $patcher2ManifestPath)) {
            $copy = Copy-TestSignedCheckoutManifest -Path $path -DestinationRoot $TestDrive
            $original = Get-Content -LiteralPath $copy -Raw | ConvertFrom-Json
            $currentPublisher = $original.repositoryOrigin -ceq 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
            if ($original.manifestVersion -eq 1) {
                (Test-GW2CitadelManifest -Manifest $original) | Should Be $currentPublisher
            } else {
                (Test-GW2CitadelPatcher2Manifest -Manifest $original) | Should Be $currentPublisher
            }
        }
    }
}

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

function New-TestProviderPe {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string[]]$Exports
    )

    $bytes = [byte[]]::new(4096)
    $pe = 0x80
    $optional = $pe + 24
    $bytes[0] = 0x4d; $bytes[1] = 0x5a
    [BitConverter]::GetBytes([int]$pe).CopyTo($bytes, 0x3c)
    $bytes[$pe] = 0x50; $bytes[$pe + 1] = 0x45
    [BitConverter]::GetBytes([uint16]0x8664).CopyTo($bytes, $pe + 4)
    [BitConverter]::GetBytes([uint16]1).CopyTo($bytes, $pe + 6)
    [BitConverter]::GetBytes([uint16]0xF0).CopyTo($bytes, $pe + 20)
    [BitConverter]::GetBytes([uint16]0x2002).CopyTo($bytes, $pe + 22)
    [BitConverter]::GetBytes([uint16]0x20B).CopyTo($bytes, $optional)
    [BitConverter]::GetBytes([uint32]0x400).CopyTo($bytes, $optional + 60)
    [BitConverter]::GetBytes([uint32]0x200).CopyTo($bytes, $optional + 112)
    [BitConverter]::GetBytes([uint32]$Exports.Count).CopyTo($bytes, 0x200 + 24)
    [BitConverter]::GetBytes([uint32]0x240).CopyTo($bytes, 0x200 + 32)
    $nameOffset = 0x280
    for ($index = 0; $index -lt $Exports.Count; $index++) {
        [BitConverter]::GetBytes([uint32]$nameOffset).CopyTo($bytes, 0x240 + (4 * $index))
        $nameBytes = [Text.Encoding]::ASCII.GetBytes($Exports[$index])
        $nameBytes.CopyTo($bytes, $nameOffset)
        $nameOffset += $nameBytes.Length + 1
    }
    [IO.File]::WriteAllBytes($Path, $bytes)
}

function Set-TestCompatibilitySource {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Text
    )

    if ($script:ProviderBinaryPolicies.ContainsKey($Name)) {
        New-TestProviderPe -Path $Path -Exports @($script:ProviderBinaryPolicies[$Name].RequiredExports)
    }
    else {
        Set-Content -LiteralPath $Path -Value $Text
    }
}

function Write-TestSignedMigrationManifest {
    param(
        [Parameter(Mandatory = $true)]$Manifest,
        [Parameter(Mandatory = $true)][string]$Path
    )

    $keyName = 'GW2Citadel-VisibleMarker-Preview-P256'
    $provider = [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
    if (-not [Security.Cryptography.CngKey]::Exists($keyName, $provider)) {
        Set-TestInconclusive "Needs the private preview signing key ($keyName), which only exists on the original build PC."
    }
    $Manifest.signature.detachedSignature = [IO.Path]::GetFileName("$Path.sig")
    $Manifest | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding UTF8
    $key = [Security.Cryptography.CngKey]::Open($keyName, $provider)
    try {
        $signer = New-Object Security.Cryptography.ECDsaCng($key)
        try {
            $signature = $signer.SignData([IO.File]::ReadAllBytes($Path), [Security.Cryptography.HashAlgorithmName]::SHA256)
            [IO.File]::WriteAllBytes("$Path.sig", $signature)
        }
        finally { $signer.Dispose() }
    }
    finally { $key.Dispose() }
}

function New-TestArcDpsConsentProof {
    param(
        [Parameter(Mandatory = $true)][string]$PendingPlanPath,
        [Parameter(Mandatory = $true)][string]$UpdaterRoot
    )

    $nonceBytes = [byte[]]::new(32)
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($nonceBytes) }
    finally { $rng.Dispose() }
    $nonce = ([BitConverter]::ToString($nonceBytes)).Replace('-', '')
    $consentRoot = Join-Path $UpdaterRoot 'official-arcdps-consents'
    New-Item -ItemType Directory -Path $consentRoot -Force | Out-Null
    $path = Join-Path $consentRoot ("$nonce.json")
    [ordered]@{
        schemaVersion = 2
        pendingPlanSha256 = (Get-FileHash -LiteralPath $PendingPlanPath -Algorithm SHA256).Hash
        nonce = $nonce
        confirmedAt = [datetimeoffset]::UtcNow.ToString('o')
    } | ConvertTo-Json | Set-Content -LiteralPath $path -Encoding UTF8
    [pscustomobject]@{
        Path = $path
        Sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        Nonce = $nonce
    }
}

function Write-TestVerifiedOwnedParentManifest {
    param(
        [Parameter(Mandatory = $true)][string]$UpdaterRoot,
        [Parameter(Mandatory = $true)][string]$ParentPath
    )

    $root = Join-Path $UpdaterRoot 'verified-owned-manifest'
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $path = Join-Path $root 'manifest.json'
    $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
    $manifest.published = $true
    $client = @($manifest.ownedAssets | Where-Object { $_.name -ceq 'GW2Citadel.exe' }) | Select-Object -First 1
    $extension = @($manifest.ownedAssets | Where-Object { $_.name -ceq 'arcdps_gw2citadel.dll' }) | Select-Object -First 1
    $client.sha256 = (Get-FileHash -LiteralPath $ParentPath -Algorithm SHA256).Hash
    $client.size = (Get-Item -LiteralPath $ParentPath).Length
    $client.compatibleGw2Build.minimum = 170001
    $client.compatibleGw2Build.maximum = 170001
    $extension.compatibleGw2Build.minimum = 170001
    $extension.compatibleGw2Build.maximum = 170001
    $manifest | Add-Member -NotePropertyName compatibilityEvidence -NotePropertyValue @([pscustomobject]@{
        gameBuild = '170001'
        officialArcDpsSha256 = ('A' * 64)
        ownedExtensionSha256 = [string]$extension.sha256
        companionProtocol = 2
    }) -Force
    Write-TestSignedMigrationManifest -Manifest $manifest -Path $path
}

Describe 'Official arcDPS one-time helper consent boundary' -Tag UpdateConsent {
    BeforeEach {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $script:consentUpdater = Join-Path $TestDrive ('consent-' + [guid]::NewGuid().ToString('N'))
        $script:consentInstall = Join-Path $script:consentUpdater 'install'
        $script:consentData = Join-Path $script:consentUpdater 'data'
        $script:consentPlan = Join-Path $script:consentUpdater 'pending-update.json'
        $script:consentStaged = Join-Path $script:consentUpdater 'staged-arcdps.dll'
        $script:consentTarget = Join-Path $script:consentUpdater 'outside-trusted-root\d3d11.dll'
        New-Item -ItemType Directory -Path $script:consentUpdater, $script:consentInstall, $script:consentData -Force | Out-Null
        Set-Content -LiteralPath $script:consentStaged -Value 'verified official bytes'
        [ordered]@{
            version = '0.2.0-preview.5'
            manifestPath = 'test'
            signaturePath = 'test'
            providerEntries = @([ordered]@{
                name = 'arcDPS'
                stagedPath = $script:consentStaged
                targetPath = $script:consentTarget
                sha256 = (Get-FileHash -LiteralPath $script:consentStaged -Algorithm SHA256).Hash
            })
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $script:consentPlan -Encoding UTF8
    }

    It 'refuses direct helper invocation for official arcDPS without a proof' {
        { Install-GW2CitadelPendingUpdate -PendingPlanPath $script:consentPlan -CurrentVersion '0.2.0-preview.4' -InstallRoot $script:consentInstall -DataRoot $script:consentData -RunningProcessNames @() } | Should Throw
        (Test-Path -LiteralPath $script:consentTarget) | Should Be $false
    }

    It 'refuses a real script entry invocation without official arcDPS proof' {
        $stdout = Join-Path $script:consentUpdater 'cli.stdout.txt'
        $stderr = Join-Path $script:consentUpdater 'cli.stderr.txt'
        $process = Start-Process -FilePath 'powershell.exe' -ArgumentList @(
            '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $repairScript,
            '-InstallPendingUpdate', '-PendingPlanPath', $script:consentPlan,
            '-CurrentVersion', '0.2.0-preview.4', '-InstallRoot', $script:consentInstall
        ) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $output = (Get-Content -LiteralPath $stdout -Raw -ErrorAction SilentlyContinue) + (Get-Content -LiteralPath $stderr -Raw -ErrorAction SilentlyContinue)

        $process.ExitCode | Should Not Be 0
        ($output | Out-String) | Should Match 'live explicit confirmation'
        (Test-Path -LiteralPath $script:consentTarget) | Should Be $false
        $result = Get-Content -LiteralPath (Join-Path $script:consentUpdater 'last-update-result.json') -Raw | ConvertFrom-Json
        $result.kind | Should Be 'ActionRequired'
        $result.acknowledged | Should Be $false
    }

    It 'refuses forged legacy JSON and command-line proof arguments' {
        $proof = New-TestArcDpsConsentProof -PendingPlanPath $script:consentPlan -UpdaterRoot $script:consentUpdater
        $stdout = Join-Path $script:consentUpdater 'forged.stdout.txt'
        $stderr = Join-Path $script:consentUpdater 'forged.stderr.txt'
        $process = Start-Process -FilePath 'powershell.exe' -ArgumentList @(
            '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $repairScript,
            '-InstallPendingUpdate', '-PendingPlanPath', $script:consentPlan,
            '-CurrentVersion', '0.2.0-preview.4', '-InstallRoot', $script:consentInstall,
            '-ArcDpsConsentPath', $proof.Path, '-ArcDpsConsentSha256', $proof.Sha256,
            '-ArcDpsConsentNonce', $proof.Nonce
        ) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdout -RedirectStandardError $stderr

        $process.ExitCode | Should Not Be 0
        (Test-Path -LiteralPath $script:consentTarget) | Should Be $false
    }

    It 'rejects a real helper whose operating-system parent is not GW2Citadel.exe' {
        $stdout = Join-Path $script:consentUpdater 'wrong-parent.stdout.txt'
        $stderr = Join-Path $script:consentUpdater 'wrong-parent.stderr.txt'
        $pipeName = "GW2Citadel.UpdateConsent.$PID.$('A' * 48)"
        $process = Start-Process -FilePath 'powershell.exe' -ArgumentList @(
            '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $repairScript,
            '-InstallPendingUpdate', '-PendingPlanPath', $script:consentPlan,
            '-CurrentVersion', '0.2.0-preview.4', '-InstallRoot', $script:consentInstall,
            '-WaitForProcessId', $PID, '-ArcDpsConsentPipeName', $pipeName
        ) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $output = (Get-Content -LiteralPath $stdout -Raw -ErrorAction SilentlyContinue) + (Get-Content -LiteralPath $stderr -Raw -ErrorAction SilentlyContinue)

        $process.ExitCode | Should Not Be 0
        ($output | Out-String) | Should Match 'not the installed GW2Citadel executable'
        (Test-Path -LiteralPath $script:consentTarget) | Should Be $false
    }

    It 'durably records a nonce as spent and rejects copied replay for identical plan bytes' {
        $nonce = '9' * 64
        $planSha256 = (Get-FileHash -LiteralPath $script:consentPlan -Algorithm SHA256).Hash

        Add-GW2CitadelSpentArcDpsAuthorization -UpdaterRoot $script:consentUpdater -PlanSha256 $planSha256 -Nonce $nonce
        $ledger = Get-Content -LiteralPath (Join-Path $script:consentUpdater 'official-arcdps-spent.json') -Raw | ConvertFrom-Json
        @($ledger.entries | Where-Object { $_.nonce -ceq $nonce }).Count | Should Be 1

        { Add-GW2CitadelSpentArcDpsAuthorization -UpdaterRoot $script:consentUpdater -PlanSha256 $planSha256 -Nonce $nonce } | Should Throw
    }

    It 'does not expose a scriptblock authorization bypass to library callers' {
        $forged = { param($planSha256) [pscustomobject]@{ PlanSha256 = $planSha256; Nonce = ('7' * 64) } }

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $script:consentPlan -CurrentVersion '0.2.0-preview.4' -InstallRoot $script:consentInstall -DataRoot $script:consentData -RunningProcessNames @() -LiveAuthorizationAction $forged } | Should Throw
        (Test-Path -LiteralPath (Join-Path $script:consentUpdater 'official-arcdps-spent.json')) | Should Be $false
    }

    It 'rejects a wrong operating-system parent even with a signed owned manifest' {
        $parentPath = Join-Path $script:consentInstall 'GW2Citadel.exe'
        Set-Content -LiteralPath $parentPath -Value 'verified parent bytes'
        Write-TestVerifiedOwnedParentManifest -UpdaterRoot $script:consentUpdater -ParentPath $parentPath
        Mock Get-CimInstance { [pscustomobject]@{ ParentProcessId = 7711 } }

        { Assert-GW2CitadelVerifiedInstallerParent -InstallRoot $script:consentInstall -UpdaterRoot $script:consentUpdater -ExpectedParentProcessId 8822 -PublicKeyPath $publicSigningKeyPath } | Should Throw
    }

    It 'rejects parent bytes that no longer match the signed owned manifest' {
        $parentPath = Join-Path $script:consentInstall 'GW2Citadel.exe'
        Set-Content -LiteralPath $parentPath -Value 'verified parent bytes'
        Write-TestVerifiedOwnedParentManifest -UpdaterRoot $script:consentUpdater -ParentPath $parentPath
        Add-Content -LiteralPath $parentPath -Value 'tampered'
        Mock Get-CimInstance { [pscustomobject]@{ ParentProcessId = 7711 } }
        Mock Get-Process { [pscustomobject]@{ Path = $parentPath } }

        { Assert-GW2CitadelVerifiedInstallerParent -InstallRoot $script:consentInstall -UpdaterRoot $script:consentUpdater -ExpectedParentProcessId 7711 -PublicKeyPath $publicSigningKeyPath } | Should Throw
    }

    It 'rejects an impostor pipe server even when a selected parent PID was supplied' {
        $pipeName = "GW2Citadel.UpdateConsent.$PID.$('B' * 48)"
        $script:impostorSpendReached = $false
        $server = [IO.Pipes.NamedPipeServerStream]::new(
            $pipeName,
            [IO.Pipes.PipeDirection]::InOut,
            1,
            [IO.Pipes.PipeTransmissionMode]::Byte,
            [IO.Pipes.PipeOptions]::Asynchronous)
        try {
            $accept = $server.WaitForConnectionAsync()
            { Request-GW2CitadelLiveArcDpsAuthorization -PipeName $pipeName -PlanSha256 ('A' * 64) -ExpectedServerProcessId ($PID + 1000) -SpendAction { $script:impostorSpendReached = $true } } | Should Throw
            $accept.GetAwaiter().GetResult()

            $script:impostorSpendReached | Should Be $false
            $server.ReadByte() | Should Be -1
        }
        finally { $server.Dispose() }
    }

    It 'accepts the actual connected pipe server process ID' {
        $pipeName = "GW2Citadel.UpdateConsent.$PID.$('D' * 48)"
        $server = [IO.Pipes.NamedPipeServerStream]::new(
            $pipeName,
            [IO.Pipes.PipeDirection]::InOut,
            1,
            [IO.Pipes.PipeTransmissionMode]::Byte,
            [IO.Pipes.PipeOptions]::Asynchronous)
        $client = [IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [IO.Pipes.PipeDirection]::InOut)
        try {
            $accept = $server.WaitForConnectionAsync()
            $client.Connect(5000)
            $accept.GetAwaiter().GetResult()

            { Assert-GW2CitadelNamedPipeServerProcessId -Pipe $client -ExpectedServerProcessId $PID } | Should Not Throw
        }
        finally { $client.Dispose(); $server.Dispose() }
    }

    foreach ($change in @('changed', 'deleted')) {
        It "refuses a $change authorized plan before recovery can mutate anything" {
            $script:recoveryMutationReached = $false
            Mock Assert-GW2CitadelVerifiedInstallerParent { }
            Mock Request-GW2CitadelLiveArcDpsAuthorization {
                param($PipeName, $PlanSha256, $ExpectedServerProcessId, $SpendAction)
                [pscustomobject]@{ PlanSha256 = $PlanSha256; Nonce = ('6' * 64) }
            }
            Mock Wait-GW2CitadelClosedInstallWindow {
                if ($change -ceq 'changed') { Add-Content -LiteralPath $script:consentPlan -Value ' ' }
                else { Remove-Item -LiteralPath $script:consentPlan -Force }
            }
            Mock Recover-GW2CitadelIncompleteTransaction { $script:recoveryMutationReached = $true }

            { Install-GW2CitadelPendingUpdate -PendingPlanPath $script:consentPlan -CurrentVersion '0.2.0-preview.4' -InstallRoot $script:consentInstall -DataRoot $script:consentData -WaitForProcessId 7711 -ArcDpsConsentPipeName "GW2Citadel.UpdateConsent.7711.$('C' * 48)" -RunningProcessNames @() } | Should Throw

            $script:recoveryMutationReached | Should Be $false
            Assert-MockCalled Recover-GW2CitadelIncompleteTransaction -Times 0 -Exactly
            (Test-Path -LiteralPath $script:consentTarget) | Should Be $false
        }
    }

}

Describe 'Transactional simplify-installation migration' -Tag Migration {
    function New-TestAddonMigrationCase {
        param([Parameter(Mandatory = $true)][string]$Name)

        $caseRoot = Join-Path $TestDrive $Name
        $gameRoot = Join-Path $caseRoot 'game'
        $installRoot = Join-Path $caseRoot 'install'
        $updaterRoot = Join-Path $caseRoot 'updater'
        $stagedExtension = Join-Path $caseRoot 'arcdps_gw2citadel.dll'
        New-Item -ItemType Directory -Path $gameRoot, $installRoot, $updaterRoot -Force | Out-Null

        New-TestProviderPe -Path (Join-Path $gameRoot 'Gw2-64.exe') -Exports @('fixture_entry')
        New-TestProviderPe -Path (Join-Path $gameRoot 'd3d11.dll') -Exports @('D3D11CreateDevice')
        New-TestProviderPe -Path $stagedExtension -Exports @('get_init_addr', 'get_release_addr')
        Set-Content -LiteralPath (Join-Path $gameRoot 'arcdps_gw2citadel.dll') -Value 'prior owned extension bytes'
        Set-Content -LiteralPath (Join-Path $installRoot 'GW2Citadel.exe') -Value 'owned companion bytes'

        foreach ($namePart in @(
            'arcdps_bridge.dll',
            'arcdps_healing_stats.dll',
            'd3d9_arcdps_table.dll',
            'arcdps_unofficial_extras.dll')) {
            Set-Content -LiteralPath (Join-Path $gameRoot $namePart) -Value "legacy bytes for $namePart"
        }
        foreach ($configName in @('arcdps_bridge.ini', 'arcdps_healing_stats.ini', 'arcdps_table.ini', 'arcdps_unofficial_extras.ini')) {
            Set-Content -LiteralPath (Join-Path $gameRoot $configName) -Value "legacy configuration for $configName"
        }
        Set-Content -LiteralPath (Join-Path $gameRoot 'arcdps_bridge.dll.old') -Value 'lookalike backup'
        Set-Content -LiteralPath (Join-Path $gameRoot 'my_arcdps_healing_stats.dll') -Value 'lookalike provider'

        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
        $manifest.published = $true
        $manifest.dataClassification = 'ephemeral signed migration test evidence'
        foreach ($asset in @($manifest.ownedAssets)) {
            $source = if ($asset.name -ceq 'GW2Citadel.exe') {
                Join-Path $installRoot 'GW2Citadel.exe'
            }
            else {
                $stagedExtension
            }
            $asset.sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
            $asset.size = (Get-Item -LiteralPath $source).Length
            $asset.compatibleGw2Build.minimum = 170001
            $asset.compatibleGw2Build.maximum = 170001
        }
        $manifest | Add-Member -NotePropertyName compatibilityEvidence -NotePropertyValue @(
            [pscustomobject]@{
                gameBuild = '170001'
                officialArcDpsSha256 = (Get-FileHash -LiteralPath (Join-Path $gameRoot 'd3d11.dll') -Algorithm SHA256).Hash
                ownedExtensionSha256 = (Get-FileHash -LiteralPath $stagedExtension -Algorithm SHA256).Hash
                companionProtocol = 2
            }
        ) -Force
        $manifestPath = Join-Path $caseRoot 'migration-patcher2.json'
        Write-TestSignedMigrationManifest -Manifest $manifest -Path $manifestPath

        $consentRoot = Join-Path $updaterRoot 'migration-consents'
        New-Item -ItemType Directory -Path $consentRoot -Force | Out-Null
        $consentPath = Join-Path $consentRoot 'approved-preview.json'
        [ordered]@{
            schemaVersion = 1
            addonDirectory = [IO.Path]::GetFullPath($gameRoot).TrimEnd('\')
            providers = @($script:GW2CitadelSupersededProviders | ForEach-Object {
                [ordered]@{
                    name = $_
                    sha256 = (Get-FileHash -LiteralPath (Join-Path $gameRoot $_) -Algorithm SHA256).Hash
                }
            })
        } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $consentPath -Encoding UTF8

        [pscustomobject]@{
            CaseRoot = $caseRoot
            GameRoot = $gameRoot
            InstallRoot = $installRoot
            UpdaterRoot = $updaterRoot
            StagedExtension = $stagedExtension
            ManifestPath = $manifestPath
            SignaturePath = "$manifestPath.sig"
            ConsentPath = $consentPath
            ConsentSha256 = (Get-FileHash -LiteralPath $consentPath -Algorithm SHA256).Hash
        }
    }

    function Invoke-TestAddonMigration {
        param(
            [Parameter(Mandatory = $true)]$Case,
            [switch]$SimulateValidationFailure,
            [scriptblock]$ProcessIdentityAction = { @() },
            [scriptblock]$WaitAction = { param($duration) },
            [scriptblock]$ValidationAction,
            [scriptblock]$BeforeAtomicMoveAction,
            [scriptblock]$AfterAtomicMoveAction,
            [scriptblock]$BeforeCommitAction
        )

        $arguments = @{
            GamePath = $Case.GameRoot
            InstallRoot = $Case.InstallRoot
            UpdaterRoot = $Case.UpdaterRoot
            ManifestPath = $Case.ManifestPath
            SignaturePath = $Case.SignaturePath
            PublicKeyPath = $publicSigningKeyPath
            GameBuild = '170001'
            StagedExtensionPath = $Case.StagedExtension
            MigrationConsentPath = $Case.ConsentPath
            MigrationConsentSha256 = $Case.ConsentSha256
            ProcessIdentityAction = $ProcessIdentityAction
            WaitAction = $WaitAction
            SimulateValidationFailure = $SimulateValidationFailure
        }
        if ($ValidationAction) { $arguments.ValidationAction = $ValidationAction }
        if ($BeforeAtomicMoveAction) { $arguments.BeforeAtomicMoveAction = $BeforeAtomicMoveAction }
        if ($AfterAtomicMoveAction) { $arguments.AfterAtomicMoveAction = $AfterAtomicMoveAction }
        if ($BeforeCommitAction) { $arguments.BeforeCommitAction = $BeforeCommitAction }
        Invoke-Patcher2Migration @arguments
    }

    It 'backs up and disables only the three superseded providers while preserving optional legacy healing' {
        $case = New-TestAddonMigrationCase -Name 'migration-success'
        $officialHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'd3d11.dll') -Algorithm SHA256).Hash
        $result = Invoke-TestAddonMigration -Case $case

        $result.Status | Should Be 'Committed'
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be (Get-FileHash -LiteralPath $case.StagedExtension -Algorithm SHA256).Hash
        foreach ($provider in @('arcdps_bridge.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $false
            (Test-Path -LiteralPath (Join-Path $result.MigrationRoot "backup\$provider")) | Should Be $true
        }
        foreach ($configName in @('arcdps_bridge.ini', 'arcdps_table.ini', 'arcdps_unofficial_extras.ini')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $configName)) | Should Be $true
            (Test-Path -LiteralPath (Join-Path $result.MigrationRoot "backup\configuration\$configName")) | Should Be $true
        }
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'arcdps_healing_stats.dll')) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'arcdps_healing_stats.ini')) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $result.MigrationRoot 'backup\arcdps_healing_stats.dll')) | Should Be $false
        (Test-Path -LiteralPath (Join-Path $result.MigrationRoot 'backup\configuration\arcdps_healing_stats.ini')) | Should Be $false
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'd3d11.dll') -Algorithm SHA256).Hash | Should Be $officialHash
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll.old')) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'my_arcdps_healing_stats.dll')) | Should Be $true
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status | Should Be 'Committed'
        [array]::IndexOf(@($journal.operations.kind), 'Validate') | Should BeLessThan ([array]::IndexOf(@($journal.operations.kind), 'Disable'))
    }

    It 'rejects provider additions or hash drift from the approved preview before mutation' {
        $case = New-TestAddonMigrationCase -Name 'migration-consent-drift'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        Set-Content -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll') -Value 'changed after approval'
        $failure = $null

        try { Invoke-TestAddonMigration -Case $case | Out-Null }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'preview|consent|changed'
        (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) | Should Be $false
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        foreach ($provider in $script:GW2CitadelSupersededProviders) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'rejects a changed consent artifact before mutation' {
        $case = New-TestAddonMigrationCase -Name 'migration-consent-tamper'
        Add-Content -LiteralPath $case.ConsentPath -Value 'tampered after approval'
        $failure = $null

        try { Invoke-TestAddonMigration -Case $case | Out-Null }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'consent changed'
        (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) | Should Be $false
        foreach ($provider in $script:GW2CitadelSupersededProviders) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'locks each consent-approved provider against writes through its exact disable move' {
        $case = New-TestAddonMigrationCase -Name 'migration-provider-lock'
        $script:providerWriteBlocked = $false
        $script:providerWriteAttempted = $false

        $result = Invoke-TestAddonMigration -Case $case -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if (-not $script:providerWriteAttempted -and $operation.Kind -ceq 'Install') {
                $script:providerWriteAttempted = $true
                try { Set-Content -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll') -Value 'racing bytes' }
                catch [IO.IOException] { $script:providerWriteBlocked = $true }
            }
        }

        $result.Status | Should Be 'Committed'
        $script:providerWriteBlocked | Should Be $true
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll')) | Should Be $false
    }

    It 'blocks rename-and-replace races and never disables replacement bytes' {
        $case = New-TestAddonMigrationCase -Name 'migration-provider-rename-race'
        $script:providerRenameBlocked = $false
        $script:providerRenameAttempted = $false

        $result = Invoke-TestAddonMigration -Case $case -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if (-not $script:providerRenameAttempted -and $operation.Kind -ceq 'Install') {
                $script:providerRenameAttempted = $true
                try {
                    Move-Item -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll') -Destination (Join-Path $case.GameRoot 'arcdps_bridge.dll.raced')
                    Set-Content -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll') -Value 'unapproved replacement bytes'
                }
                catch [IO.IOException] { $script:providerRenameBlocked = $true }
            }
        }

        $result.Status | Should Be 'Committed'
        $script:providerRenameBlocked | Should Be $true
        (Test-Path -LiteralPath (Join-Path $case.GameRoot 'arcdps_bridge.dll.raced')) | Should Be $false
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $disabledBridge = @($journal.legacyProviders | Where-Object name -ceq 'arcdps_bridge.dll') | Select-Object -First 1
        (Get-GW2CitadelFileSha256Strict -Path $disabledBridge.disabled) | Should Be $disabledBridge.sha256
    }

    It 'restores the complete prior layout when extension validation fails' {
        $case = New-TestAddonMigrationCase -Name 'migration-validation-rollback'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $priorHashes = @{}
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            $priorHashes[$provider] = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot $provider) -Algorithm SHA256).Hash
        }

        $failure = $null
        try { Invoke-TestAddonMigration -Case $case -SimulateValidationFailure | Out-Null }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'validation'
        $journal = if (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) {
            Get-ChildItem -LiteralPath (Join-Path $case.UpdaterRoot 'migrations') -Recurse -Filter 'migration.json' | Select-Object -First 1
        }
        else { $null }
        if ($journal) {
            $recovery = Get-Content -LiteralPath $journal.FullName -Raw | ConvertFrom-Json
            $recovery.error | Should BeNullOrEmpty
            $recovery.status | Should Be 'Recovered'
        }
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        foreach ($provider in $priorHashes.Keys) {
            (Get-FileHash -LiteralPath (Join-Path $case.GameRoot $provider) -Algorithm SHA256).Hash | Should Be $priorHashes[$provider]
        }
    }

    It 'writes the durable pending operation before every same-volume move' {
        $case = New-TestAddonMigrationCase -Name 'migration-write-ahead'
        $script:observedWriteAhead = 0
        $result = Invoke-TestAddonMigration -Case $case -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
            $journal.pendingOperation.source | Should Be $operation.Source
            $journal.pendingOperation.destination | Should Be $operation.Destination
            (Test-Path -LiteralPath $operation.Source) | Should Be $true
            $script:observedWriteAhead++
        }

        $result.Status | Should Be 'Committed'
        $script:observedWriteAhead | Should BeGreaterThan 4
    }

    It 'waits for active game processes and rejects a process that races validation' {
        $case = New-TestAddonMigrationCase -Name 'migration-process-race'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $script:processWaits = 0
        $script:validationReached = $false
        $script:launchBlocked = $false
        $failure = $null
        try {
            Invoke-TestAddonMigration -Case $case `
                -ProcessIdentityAction {
                    if ($script:processWaits -eq 0) { return @('Gw2-64') }
                    if ($script:validationReached) { return @('GW2Citadel') }
                    return @()
                } `
                -WaitAction { param($duration) $script:processWaits++ } `
                -ValidationAction {
                    try {
                        $probe = [IO.File]::Open((Join-Path $case.GameRoot 'Gw2-64.exe'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                        $probe.Dispose()
                    }
                    catch [IO.IOException] { $script:launchBlocked = $true }
                    $script:validationReached = $true
                    return $true
                }
        }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'process'
        $script:processWaits | Should Be 1
        $script:launchBlocked | Should Be $true
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'compatibility.json')) | Should Be $false
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'rolls back all changes after an interrupted provider move' {
        $case = New-TestAddonMigrationCase -Name 'migration-interruption'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $script:disabledMoves = 0
        $failure = $null
        try {
            Invoke-TestAddonMigration -Case $case -AfterAtomicMoveAction {
                param($journalPath, $operation)
                if ($operation.Kind -ceq 'Disable') {
                    $script:disabledMoves++
                    if ($script:disabledMoves -eq 2) { throw 'simulated migration interruption' }
                }
            }
        }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'simulated migration interruption'
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'recovers when interrupted after a write-ahead record but before its first move' {
        $case = New-TestAddonMigrationCase -Name 'migration-before-first-move'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $script:beforeMoveInterrupted = $false
        $failure = $null
        try {
            Invoke-TestAddonMigration -Case $case -BeforeAtomicMoveAction {
                param($journalPath, $operation)
                if (-not $script:beforeMoveInterrupted) {
                    $script:beforeMoveInterrupted = $true
                    throw 'simulated interruption before first move'
                }
            } | Out-Null
        }
        catch { $failure = $_ }

        $failure.Exception.Message | Should Match 'simulated interruption before first move'
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
        $journal = if (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) {
            Get-ChildItem -LiteralPath (Join-Path $case.UpdaterRoot 'migrations') -Recurse -Filter 'migration.json' | Select-Object -First 1
        }
        else { $null }
        $recovery = Get-Content -LiteralPath $journal.FullName -Raw | ConvertFrom-Json
        $recovery.error | Should BeNullOrEmpty
        $recovery.status | Should Be 'Recovered'
    }

    It 'recovers a prepared journal left after all file moves and restores prior compatibility state' {
        $case = New-TestAddonMigrationCase -Name 'migration-late-recovery'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $compatibilityState = Join-Path $case.UpdaterRoot 'compatibility.json'
        $result = Invoke-TestAddonMigration -Case $case
        (Test-Path -LiteralPath $compatibilityState) | Should Be $true
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status = 'Prepared'
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8

        Recover-Patcher2Migrations -GamePath $case.GameRoot -UpdaterRoot $case.UpdaterRoot

        ((Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json).status) | Should Be 'Recovered'
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        (Test-Path -LiteralPath $compatibilityState) | Should Be $false
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'refuses a locked exact provider and restores the prior extension without deleting files' {
        $case = New-TestAddonMigrationCase -Name 'migration-locked-provider'
        $priorExtensionHash = (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
        $lockedPath = Join-Path $case.GameRoot 'arcdps_bridge.dll'
        $locked = [IO.File]::Open($lockedPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        $failure = $null
        try {
            try { Invoke-TestAddonMigration -Case $case | Out-Null }
            catch { $failure = $_ }
        }
        finally { $locked.Dispose() }

        $failure | Should Not Be $null
        $journal = if (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) {
            Get-ChildItem -LiteralPath (Join-Path $case.UpdaterRoot 'migrations') -Recurse -Filter 'migration.json' | Select-Object -First 1
        }
        else { $null }
        if ($journal) {
            ((Get-Content -LiteralPath $journal.FullName -Raw | ConvertFrom-Json).status) | Should Be 'Recovered'
        }
        (Get-FileHash -LiteralPath (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $priorExtensionHash
        foreach ($provider in @('arcdps_bridge.dll', 'arcdps_healing_stats.dll', 'd3d9_arcdps_table.dll', 'arcdps_unofficial_extras.dll')) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider)) | Should Be $true
        }
    }

    It 'rejects unsigned or unpublished owned-extension evidence before creating a migration' {
        $case = New-TestAddonMigrationCase -Name 'migration-signed-gate'
        Add-Content -LiteralPath $case.ManifestPath -Value 'tampered'
        $failure = $null
        try { Invoke-TestAddonMigration -Case $case | Out-Null }
        catch { $failure = $_ }
        $failure.Exception.Message | Should Match 'sign'
        (Test-Path -LiteralPath (Join-Path $case.UpdaterRoot 'migrations')) | Should Be $false
    }

    It 'retains recovery launch exclusion before the first rollback mutation' {
        $case = New-TestAddonMigrationCase -Name 'migration-recovery-launch-exclusion'
        $result = Invoke-TestAddonMigration -Case $case
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status = 'Prepared'
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8
        $script:recoveryLaunchBlocked = $false

        Recover-Patcher2Migrations -GamePath $case.GameRoot -InstallRoot $case.InstallRoot -UpdaterRoot $case.UpdaterRoot -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if (-not $script:recoveryLaunchBlocked -and $operation.Kind -ceq 'Rollback') {
                try {
                    $probe = [IO.File]::Open((Join-Path $case.GameRoot 'Gw2-64.exe'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                    $probe.Dispose()
                }
                catch [IO.IOException] { $script:recoveryLaunchBlocked = $true }
            }
        }

        $script:recoveryLaunchBlocked | Should Be $true
        ((Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json).status) | Should Be 'Recovered'
    }

    It 'reconstructs a corrupt disabled provider from its verified dated backup before activation' {
        $case = New-TestAddonMigrationCase -Name 'migration-corrupt-provider-holding'
        $originalHash = (Get-GW2CitadelFileSha256Strict -Path (Join-Path $case.GameRoot 'arcdps_bridge.dll'))
        $result = Invoke-TestAddonMigration -Case $case
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status = 'Prepared'
        $bridge = @($journal.legacyProviders | Where-Object name -ceq 'arcdps_bridge.dll') | Select-Object -First 1
        Set-Content -LiteralPath $bridge.disabled -Value 'corrupt disabled bytes'
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8

        Recover-Patcher2Migrations -GamePath $case.GameRoot -InstallRoot $case.InstallRoot -UpdaterRoot $case.UpdaterRoot

        (Get-GW2CitadelFileSha256Strict -Path $bridge.source) | Should Be $originalHash
        ((Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json).status) | Should Be 'Recovered'
    }

    It 'reconstructs corrupt prior extension and compatibility holding bytes from verified backups' {
        $case = New-TestAddonMigrationCase -Name 'migration-corrupt-prior-holding'
        $priorCompatibility = Join-Path $case.UpdaterRoot 'compatibility.json'
        Set-Content -LiteralPath $priorCompatibility -Value 'prior compatibility bytes'
        $priorCompatibilityHash = Get-GW2CitadelFileSha256Strict -Path $priorCompatibility
        $priorExtensionHash = Get-GW2CitadelFileSha256Strict -Path (Join-Path $case.GameRoot 'arcdps_gw2citadel.dll')
        $result = Invoke-TestAddonMigration -Case $case
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status = 'Prepared'
        Set-Content -LiteralPath $journal.extension.priorHolding -Value 'corrupt prior extension holding'
        Set-Content -LiteralPath $journal.compatibility.priorHolding -Value 'corrupt prior compatibility holding'
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8

        Recover-Patcher2Migrations -GamePath $case.GameRoot -InstallRoot $case.InstallRoot -UpdaterRoot $case.UpdaterRoot

        (Get-GW2CitadelFileSha256Strict -Path $journal.extension.target) | Should Be $priorExtensionHash
        (Get-GW2CitadelFileSha256Strict -Path $journal.compatibility.target) | Should Be $priorCompatibilityHash
        ((Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json).status) | Should Be 'Recovered'
    }

    It 'retains installed extension compatibility bytes and all exact provider paths through commit' {
        $case = New-TestAddonMigrationCase -Name 'migration-final-commit-locks'
        $script:extensionCommitWriteBlocked = $false
        $script:compatibilityCommitWriteBlocked = $false
        $script:providerCommitWritesBlocked = 0

        $result = Invoke-TestAddonMigration -Case $case -BeforeCommitAction {
            param($journalPath)
            $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
            try { Set-Content -LiteralPath $journal.extension.target -Value 'racing installed extension' }
            catch [IO.IOException] { $script:extensionCommitWriteBlocked = $true }
            try { Set-Content -LiteralPath $journal.compatibility.target -Value 'racing compatibility state' }
            catch [IO.IOException] { $script:compatibilityCommitWriteBlocked = $true }
            foreach ($provider in $script:GW2CitadelSupersededProviders) {
                try { Set-Content -LiteralPath (Join-Path $journal.gameRoot $provider) -Value 'racing provider reintroduction' }
                catch [IO.IOException] { $script:providerCommitWritesBlocked++ }
            }
        }

        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $script:extensionCommitWriteBlocked | Should Be $true
        $script:compatibilityCommitWriteBlocked | Should Be $true
        $script:providerCommitWritesBlocked | Should Be $script:GW2CitadelSupersededProviders.Count
        (Get-GW2CitadelFileSha256Strict -Path $journal.extension.target) | Should Be $journal.extension.installedSha256
        (Get-GW2CitadelFileSha256Strict -Path $journal.compatibility.target) | Should Be $journal.compatibility.publishedSha256
        foreach ($provider in $script:GW2CitadelSupersededProviders) {
            (Test-Path -LiteralPath (Join-Path $case.GameRoot $provider) -PathType Leaf) | Should Be $false
        }
        $journal.status | Should Be 'Committed'
    }

    It 'locks and post-verifies the exact validated compatibility bytes during publication' {
        $case = New-TestAddonMigrationCase -Name 'migration-compatibility-publish-race'
        $script:compatibilityPublishWriteBlocked = $false
        $result = Invoke-TestAddonMigration -Case $case -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if ($operation.Source -like '*validated-compatibility.json') {
                try { Set-Content -LiteralPath $operation.Source -Value 'racing compatibility bytes' }
                catch [IO.IOException] { $script:compatibilityPublishWriteBlocked = $true }
            }
        }

        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $script:compatibilityPublishWriteBlocked | Should Be $true
        (Get-GW2CitadelFileSha256Strict -Path $journal.compatibility.target) | Should Be $journal.compatibility.publishedSha256
    }

    It 'retains verified rollback source handles while reactivating providers compatibility and the prior extension' {
        $case = New-TestAddonMigrationCase -Name 'migration-rollback-source-locks'
        $priorCompatibility = Join-Path $case.UpdaterRoot 'compatibility.json'
        Set-Content -LiteralPath $priorCompatibility -Value 'prior compatibility bytes'
        $result = Invoke-TestAddonMigration -Case $case
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $journal.status = 'Prepared'
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8
        $script:rollbackSourceWritesBlocked = 0

        Recover-Patcher2Migrations -GamePath $case.GameRoot -InstallRoot $case.InstallRoot -UpdaterRoot $case.UpdaterRoot -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if ($operation.Kind -ceq 'Rollback' -and -not [string]::IsNullOrWhiteSpace([string]$operation.Sha256)) {
                try { Set-Content -LiteralPath $operation.Source -Value 'racing corrupt restore bytes' }
                catch [IO.IOException] { $script:rollbackSourceWritesBlocked++ }
            }
        }

        $script:rollbackSourceWritesBlocked | Should Be ($script:GW2CitadelSupersededProviders.Count + 2)
        $recovered = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $recovered.status | Should Be 'Recovered'
        (Get-GW2CitadelFileSha256Strict -Path $recovered.extension.target) | Should Be $recovered.extension.priorSha256
        (Get-GW2CitadelFileSha256Strict -Path $recovered.compatibility.target) | Should Be $recovered.compatibility.priorSha256
        foreach ($entry in @($recovered.legacyProviders)) {
            (Get-GW2CitadelFileSha256Strict -Path $entry.source) | Should Be $entry.sha256
        }
    }

    It 'finishes committed provider-path reservation cleanup under startup launch exclusion' {
        $case = New-TestAddonMigrationCase -Name 'migration-committed-cleanup-recovery'
        $result = Invoke-TestAddonMigration -Case $case
        $journal = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $reservation = @($journal.reservations | Where-Object name -ceq 'arcdps_bridge.dll') | Select-Object -First 1
        [IO.File]::Move([string]$reservation.holding, [string]$reservation.source)
        $journal.cleanupCompletedUtc = $null
        $journal | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $result.JournalPath -Encoding UTF8
        $script:cleanupLaunchBlocked = $false

        Recover-Patcher2Migrations -GamePath $case.GameRoot -InstallRoot $case.InstallRoot -UpdaterRoot $case.UpdaterRoot -BeforeAtomicMoveAction {
            param($journalPath, $operation)
            if ($operation.Kind -ceq 'Cleanup') {
                try {
                    $probe = [IO.File]::Open((Join-Path $case.GameRoot 'Gw2-64.exe'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                    $probe.Dispose()
                }
                catch [IO.IOException] { $script:cleanupLaunchBlocked = $true }
            }
        }

        $recovered = Get-Content -LiteralPath $result.JournalPath -Raw | ConvertFrom-Json
        $recovered.status | Should Be 'Committed'
        $recovered.cleanupCompletedUtc | Should Not BeNullOrEmpty
        $script:cleanupLaunchBlocked | Should Be $true
        (Test-Path -LiteralPath $reservation.source) | Should Be $false
        (Get-GW2CitadelFileSha256Strict -Path $reservation.holding) | Should Be $reservation.sha256
    }
}

function New-TestPatcher2Decisions {
    param(
        [string]$GameBuild = '170001',
        [switch]$Compatible
    )

    $decisions = New-GW2CitadelUnknownBuildDecisions -GameBuild $GameBuild
    if ($Compatible) {
        foreach ($name in @('gw2Build', 'officialArcDps', 'extension', 'companionProtocol', 'mumbleLink', 'apiCache', 'recognitionData', 'reportSchema')) {
            $decisions[$name].state = 'Compatible'
            $decisions[$name].reason = 'Verified compatibility evidence.'
            $decisions[$name].requiredVersion = [string]$decisions[$name].observedVersion
            $decisions[$name].canRun = $true
        }
    }
    return $decisions
}

function Write-TestSignedPatcher2Manifest {
    param(
        [Parameter(Mandatory = $true)]$Manifest,
        [Parameter(Mandatory = $true)][string]$Path
    )

    # This creates only an ephemeral, non-committed test manifest and uses the
    # existing preview signing fixture. It does not introduce another trust key.
    $keyName = 'GW2Citadel-VisibleMarker-Preview-P256'
    $provider = [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
    if (-not [Security.Cryptography.CngKey]::Exists($keyName, $provider)) {
        Set-TestInconclusive "Needs the private preview signing key ($keyName), which only exists on the original build PC."
    }
    $Manifest.signature.detachedSignature = [IO.Path]::GetFileName("$Path.sig")
    $Manifest | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding UTF8
    $key = [Security.Cryptography.CngKey]::Open($keyName, $provider)
    try {
        $signer = New-Object Security.Cryptography.ECDsaCng($key)
        try {
            $signature = $signer.SignData([IO.File]::ReadAllBytes($Path), [Security.Cryptography.HashAlgorithmName]::SHA256)
            [IO.File]::WriteAllBytes("$Path.sig", $signature)
        }
        finally { $signer.Dispose() }
    }
    finally { $key.Dispose() }
}

function New-TestProductionEntryPatcher2Case {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [string]$ManifestBuild = '170001'
    )

    $caseRoot = Join-Path $TestDrive $Name
    $gameRoot = Join-Path $caseRoot 'game'
    $installRoot = Join-Path $caseRoot 'install'
    $updaterRoot = Join-Path $caseRoot 'updater'
    New-Item -ItemType Directory -Path $gameRoot, $installRoot, $updaterRoot -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $gameRoot 'Gw2-64.exe') -Value 'local installation marker with no authoritative build metadata'
    $officialPath = Join-Path $gameRoot 'd3d11.dll'
    $extensionPath = Join-Path $gameRoot 'arcdps_gw2citadel.dll'
    $clientPath = Join-Path $installRoot 'GW2Citadel.exe'
    New-TestProviderPe -Path $officialPath -Exports @('D3D11CreateDevice')
    New-TestProviderPe -Path $extensionPath -Exports @('get_init_addr', 'get_release_addr')
    Set-Content -LiteralPath $clientPath -Value 'ephemeral owned client test bytes'

    $manifestPath = Join-Path $caseRoot 'authorized-patcher2.json'
    $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
    $manifest.published = $true
    $manifest.dataClassification = 'non-production ephemeral signed test evidence'
    foreach ($asset in @($manifest.ownedAssets)) {
        $source = if ($asset.name -ceq 'GW2Citadel.exe') { $clientPath } else { $extensionPath }
        $asset.sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        $asset.size = (Get-Item -LiteralPath $source).Length
        $asset.compatibleGw2Build.minimum = [long]$ManifestBuild
        $asset.compatibleGw2Build.maximum = [long]$ManifestBuild
    }
    $manifest | Add-Member -NotePropertyName compatibilityEvidence -NotePropertyValue @(
        [pscustomobject]@{
            gameBuild = $ManifestBuild
            officialArcDpsSha256 = (Get-FileHash -LiteralPath $officialPath -Algorithm SHA256).Hash
            ownedExtensionSha256 = (Get-FileHash -LiteralPath $extensionPath -Algorithm SHA256).Hash
            companionProtocol = 2
        }
    ) -Force
    Write-TestSignedPatcher2Manifest -Manifest $manifest -Path $manifestPath
    Write-GW2CitadelArcObservationState -Path (Join-Path $updaterRoot 'arc-observation-state.json') -Version 'current-version' -Md5 'current-md5' -Sha256 ('A' * 64) -Status 'Installed' | Out-Null

    [pscustomobject]@{
        GameRoot = $gameRoot
        InstallRoot = $installRoot
        UpdaterRoot = $updaterRoot
        StatePath = (Join-Path $caseRoot 'compatibility.json')
        ManifestPath = $manifestPath
    }
}

function Invoke-TestProductionEntryPatcher2Check {
    param([Parameter(Mandatory = $true)]$Case)

    & $repairScript -RunProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -Patcher2ManifestPath $Case.ManifestPath -Patcher2SignaturePath "$($Case.ManifestPath).sig" -PublicKeyPath $publicSigningKeyPath -GamePath $Case.GameRoot -InstallRoot $Case.InstallRoot -CompatibilityStatePath $Case.StatePath -UpdaterRoot $Case.UpdaterRoot | Out-Null
}

Describe 'Patcher 2 compatibility state and owned manifest' {
    It 'contains only the two owned files and never claims official arcDPS as an owned asset' {
        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath

        (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $true
        @($manifest.ownedAssets).Count | Should Be 2
        @($manifest.ownedAssets.name) | Should Be @('GW2Citadel.exe', 'arcdps_gw2citadel.dll')
        @($manifest.ownedAssets | Where-Object name -ceq 'd3d11.dll').Count | Should Be 0
        @($manifest.optionalLegacyProviders).Count | Should Be 1
        $manifest.optionalLegacyProviders[0].name | Should Be 'arcdps_healing_stats.dll'
        $manifest.optionalLegacyProviders[0].required | Should Be $false
        $manifest.optionalLegacyProviders[0].ownedByGW2Citadel | Should Be $false
        $manifest.optionalLegacyProviders[0].migrationAction | Should Be 'preserve'
        $manifest.optionalLegacyProviders[0].liveReception | Should Be 'not provided by owned extension'
        $manifest.repositoryOrigin | Should Be 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
        $manifest.published | Should Be $false
        $manifest.dataClassification | Should Match 'non-production'

        foreach ($asset in $manifest.ownedAssets) {
            $asset.downloadUrl | Should Match '^https://github\.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/'
            $asset.sha256 | Should Match '^[A-F0-9]{64}$'
            ([long]$asset.size) | Should BeGreaterThan 0
            $asset.target | Should Not BeNullOrEmpty
            ([long]$asset.compatibleGw2Build.minimum) | Should BeGreaterThan 0
            ([long]$asset.compatibleGw2Build.maximum) | Should BeGreaterThan 0
        }
    }

    It 'rejects d3d11.dll and non-GitHub origins from an owned manifest' {
        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
        $manifest.ownedAssets += [pscustomobject]@{
            name = 'd3d11.dll'
            downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/d3d11.dll'
            sha256 = ('A' * 64)
            size = 1
            target = 'd3d11.dll'
            compatibleGw2Build = [pscustomobject]@{ minimum = 1; maximum = 1 }
        }
        (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false

        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
        $manifest.ownedAssets[0].downloadUrl = 'https://example.invalid/GW2Citadel.exe'
        (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false
    }

    It 'rejects issue source and wrong-filename URLs for owned release assets' {
        $invalidUrls = @(
            'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/issues/1/GW2Citadel.exe',
            'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/source/GW2Citadel.exe',
            'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/not-the-client.exe'
        )
        foreach ($invalidUrl in $invalidUrls) {
            $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
            $manifest.ownedAssets[0].downloadUrl = $invalidUrl

            (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false
        }
    }

    It 'rejects changed owned targets and unsafe official-provider defaults' {
        foreach ($assetName in @('GW2Citadel.exe', 'arcdps_gw2citadel.dll')) {
            $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
            ($manifest.ownedAssets | Where-Object name -ceq $assetName).target = 'wrong\target.bin'
            (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false
        }

        $officialMutations = @(
            @{ field = 'name'; value = 'arcdps.dll' },
            @{ field = 'ownedByGW2Citadel'; value = $true },
            @{ field = 'downloadUrl'; value = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/d3d11.dll' },
            @{ field = 'requiresUserConfirmation'; value = $false },
            @{ field = 'requiresUserConfirmation'; value = 'true' }
        )
        foreach ($mutation in $officialMutations) {
            $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
            $manifest.officialProvider.($mutation.field) = $mutation.value
            (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false
        }

        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
        $manifest.published = 'false'
        (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false

        foreach ($mutation in @(
            @{ field = 'name'; value = 'different.dll' },
            @{ field = 'required'; value = $true },
            @{ field = 'ownedByGW2Citadel'; value = $true },
            @{ field = 'migrationAction'; value = 'disable' },
            @{ field = 'liveReception'; value = 'provided by owned extension' }
        )) {
            $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
            $manifest.optionalLegacyProviders[0].($mutation.field) = $mutation.value
            (Test-GW2CitadelPatcher2Manifest -Manifest $manifest) | Should Be $false
        }
    }

    It 'parses the exact signed byte snapshot even if the source path changes after reading' {
        $caseRoot = Join-Path $TestDrive 'signed-byte-binding'
        New-Item -ItemType Directory -Path $caseRoot | Out-Null
        $manifestPath = Join-Path $caseRoot 'manifest.json'
        $signaturePath = "$manifestPath.sig"
        $certPath = Join-Path $caseRoot 'unit-test.cer'
        $testKey = [Security.Cryptography.ECDsaCng]::new(256)
        $savedPin = $script:GW2CitadelPreviewPublicKeySha256
        try {
            $sha256 = [Security.Cryptography.HashAlgorithmName]::SHA256
            $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=GW2Citadel unit test', $testKey, $sha256)
            $cert = $request.CreateSelfSigned([datetimeoffset]::UtcNow.AddMinutes(-1), [datetimeoffset]::UtcNow.AddHours(1))
            [IO.File]::WriteAllBytes($certPath, $cert.RawData)
            $fixture = New-TestStudioManifest -Path $patcher2ManifestPath
            $fixture.signature.publicKeySha256 = (Get-FileHash $certPath -Algorithm SHA256).Hash
            $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
            [IO.File]::WriteAllBytes($signaturePath, $testKey.SignData([IO.File]::ReadAllBytes($manifestPath), $sha256))

            (Test-GW2CitadelManifestSignature $manifestPath $signaturePath $certPath) | Should Be $false
            $script:GW2CitadelPreviewPublicKeySha256 = $fixture.signature.publicKeySha256
            $manifest = Get-GW2CitadelVerifiedPatcher2Manifest -ManifestPath $manifestPath -SignaturePath $signaturePath -PublicKeyPath $certPath -AfterSnapshotAction {
                Set-Content -LiteralPath $manifestPath -Value '{"repositoryOrigin":"https://example.invalid"}'
            }
            $manifest.repositoryOrigin | Should Be 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
            (Get-Content -LiteralPath $manifestPath -Raw) | Should Match 'example.invalid'
        } finally {
            $script:GW2CitadelPreviewPublicKeySha256 = $savedPin
            if ($cert) { $cert.Dispose() }
            $testKey.Dispose()
        }
    }

    It 'does not erase a staged provider plan on a later empty check' {
        $statePath = Join-Path $TestDrive 'patcher2-state.json'
        $decisions = New-TestPatcher2Decisions
        $providers = @(
            [pscustomobject]@{ name = 'official arcDPS'; stagedPath = 'stage\d3d11.dll'; sha256 = ('A' * 64) },
            [pscustomobject]@{ name = 'owned extension'; stagedPath = 'stage\arcdps_gw2citadel.dll'; sha256 = ('B' * 64) }
        )

        Write-GW2CitadelPatcher2State -Path $statePath -Decisions $decisions -PendingProviders $providers | Out-Null
        $second = Write-GW2CitadelPatcher2State -Path $statePath -Decisions $decisions -PendingProviders @()

        @($second.pending.providers).Count | Should Be 2
        @((Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json).pending.providers).Count | Should Be 2
    }

    It 'rejects zero or incomplete component decisions' {
        $statePath = Join-Path $TestDrive 'incomplete-patcher2-state.json'
        { Write-GW2CitadelPatcher2State -Path $statePath -Decisions @() } | Should Throw

        $incomplete = New-TestPatcher2Decisions
        $incomplete.Remove('reportSchema')
        { Write-GW2CitadelPatcher2State -Path $statePath -Decisions $incomplete } | Should Throw
        (Test-Path -LiteralPath $statePath) | Should Be $false
    }

    It 'rejects invalid state timestamp run flag and required decision strings' {
        $mutations = @(
            @{ field = 'state'; value = 'Unknown' },
            @{ field = 'checkedAt'; value = 'not-a-time' },
            @{ field = 'canRun'; value = 'false' },
            @{ field = 'reason'; value = '' },
            @{ field = 'observedVersion'; value = ' ' },
            @{ field = 'requiredVersion'; value = '' }
        )
        foreach ($mutation in $mutations) {
            $decisions = New-TestPatcher2Decisions
            $decisions.extension[$mutation.field] = $mutation.value
            $statePath = Join-Path $TestDrive ("invalid-$($mutation.field).json")

            { Write-GW2CitadelPatcher2State -Path $statePath -Decisions $decisions } | Should Throw
        }
    }

    It 'persists a new-build pending gate before failed manifest verification' {
        $statePath = Join-Path $TestDrive 'pre-network-pending.json'
        Write-GW2CitadelPatcher2State -Path $statePath -Decisions (New-TestPatcher2Decisions -GameBuild '170000' -Compatible) | Out-Null
        Mock Get-GW2CitadelVerifiedManifest {
            $duringCheck = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
            $duringCheck.gw2Build.observedVersion | Should Be '170001'
            $duringCheck.extension.state | Should Be 'Pending'
            throw 'simulated manifest failure'
        }

        { Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.5' -ManifestPath 'fixture' -SignaturePath 'fixture.sig' -PublicKeyPath 'fixture.cer' -UpdaterRoot (Join-Path $TestDrive 'pre-network-updater') -GameBuild '170001' -OfficialGameBuild '170001' -CompatibilityStatePath $statePath } | Should Throw

        $afterFailure = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        @($afterFailure.PSObject.Properties.Name | Where-Object { $_ -in @('gw2Build', 'officialArcDps', 'extension', 'companionProtocol', 'mumbleLink', 'apiCache', 'recognitionData', 'reportSchema') }).Count | Should Be 8
        $afterFailure.extension.state | Should Be 'Pending'
        $afterFailure.extension.canRun | Should Be $false
    }

    It 'discards corrupt preserved providers rather than leaving a stale compatible build after failure' {
        $statePath = Join-Path $TestDrive 'corrupt-provider-pre-network.json'
        Write-GW2CitadelPatcher2State -Path $statePath -Decisions (New-TestPatcher2Decisions -GameBuild '170000' -Compatible) | Out-Null
        $stale = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        $stale.pending.providers = @([pscustomobject]@{ name = 'owned extension'; stagedPath = ''; sha256 = 'bad' })
        $stale | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $statePath -Encoding UTF8
        Mock Get-GW2CitadelVerifiedManifest { throw 'simulated manifest failure' }

        { Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.5' -ManifestPath 'fixture' -SignaturePath 'fixture.sig' -PublicKeyPath 'fixture.cer' -UpdaterRoot (Join-Path $TestDrive 'corrupt-provider-updater') -GameBuild '170001' -OfficialGameBuild '170001' -CompatibilityStatePath $statePath } | Should Throw

        $afterFailure = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        $afterFailure.gw2Build.observedVersion | Should Be '170001'
        $afterFailure.extension.state | Should Be 'Pending'
        @($afterFailure.pending.providers).Count | Should Be 0
    }

    It 'writes all eight decisions while keeping safe features available for an unknown build' {
        $statePath = Join-Path $TestDrive 'unknown-build-state.json'
        $decisions = New-GW2CitadelUnknownBuildDecisions -GameBuild '170001'

        $state = Write-GW2CitadelPatcher2State -Path $statePath -Decisions $decisions

        @($state.PSObject.Properties.Name | Where-Object { $_ -in @('gw2Build', 'officialArcDps', 'extension', 'companionProtocol', 'mumbleLink', 'apiCache', 'recognitionData', 'reportSchema') }).Count | Should Be 8
        $state.extension.state | Should Be 'Pending'
        $state.extension.canRun | Should Be $false
        $state.mumbleLink.canRun | Should Be $true
        $state.apiCache.canRun | Should Be $true
    }
}

Describe 'Patcher 2 real production authorization path' {
    It 'preserves exact-build compatible authorization through real startup and ordinary production checks' -Skip:$LegacySignedPreviewUnavailable {
        $statePath = Join-Path $TestDrive 'same-build-production-state.json'
        Write-GW2CitadelPatcher2State -Path $statePath -Decisions (New-TestPatcher2Decisions -GameBuild '170001' -Compatible) | Out-Null
        $arguments = @{
            CurrentVersion = $currentPreviewVersion
            ManifestPath = $previewManifestPath
            SignaturePath = "$previewManifestPath.sig"
            PublicKeyPath = $publicSigningKeyPath
            UpdaterRoot = (Join-Path $TestDrive 'same-build-production-updater')
            GameBuild = '170001'
            OfficialGameBuild = '170001'
            CompatibilityStatePath = $statePath
            InstalledArcVersion = 'current-version'
            InstalledArcMd5 = 'current-md5'
            MetadataAction = { [pscustomobject]@{ Version = 'current-version'; Md5 = 'current-md5' } }
        }

        Invoke-GW2CitadelProductionUpdateCheck @arguments | Out-Null
        Invoke-GW2CitadelProductionUpdateCheck @arguments | Out-Null

        $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be '170001'
        $state.extension.state | Should Be 'Compatible'
        $state.extension.canRun | Should Be $true
    }

    It 'leaves a changed build pending through the real production helper when only unpublished evidence exists' -Skip:$LegacySignedPreviewUnavailable {
        $statePath = Join-Path $TestDrive 'changed-build-production-state.json'
        Write-GW2CitadelPatcher2State -Path $statePath -Decisions (New-TestPatcher2Decisions -GameBuild '170000' -Compatible) | Out-Null

        Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -Patcher2ManifestPath $patcher2ManifestPath -Patcher2SignaturePath "$patcher2ManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $TestDrive 'changed-build-production-updater') -GameBuild '170001' -OfficialGameBuild '170001' -CompatibilityStatePath $statePath -InstalledArcVersion 'current-version' -InstalledArcMd5 'current-md5' -MetadataAction { [pscustomobject]@{ Version = 'current-version'; Md5 = 'current-md5' } } | Out-Null

        $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be '170001'
        $state.extension.state | Should Be 'Pending'
        $state.extension.canRun | Should Be $false
        $state.mumbleLink.canRun | Should Be $true
        $state.apiCache.canRun | Should Be $true
    }

    It 'promotes pending only from a verified published manifest matching the observed build and live bytes' {
        $caseRoot = Join-Path $TestDrive 'signed-patcher2-promotion'
        $gameRoot = Join-Path $caseRoot 'game'
        $installRoot = Join-Path $caseRoot 'install'
        New-Item -ItemType Directory -Path $gameRoot, $installRoot -Force | Out-Null
        $officialPath = Join-Path $gameRoot 'd3d11.dll'
        $extensionPath = Join-Path $gameRoot 'arcdps_gw2citadel.dll'
        $clientPath = Join-Path $installRoot 'GW2Citadel.exe'
        New-TestProviderPe -Path $officialPath -Exports @('D3D11CreateDevice')
        New-TestProviderPe -Path $extensionPath -Exports @('get_init_addr', 'get_release_addr')
        Set-Content -LiteralPath $clientPath -Value 'ephemeral owned client test bytes'

        $manifestPath = Join-Path $caseRoot 'authorized-patcher2.json'
        $manifest = New-TestStudioManifest -Path $patcher2ManifestPath
        $manifest.published = $true
        $manifest.dataClassification = 'non-production ephemeral signed test evidence'
        foreach ($asset in @($manifest.ownedAssets)) {
            $source = if ($asset.name -ceq 'GW2Citadel.exe') { $clientPath } else { $extensionPath }
            $asset.sha256 = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
            $asset.size = (Get-Item -LiteralPath $source).Length
            $asset.compatibleGw2Build.minimum = 170001
            $asset.compatibleGw2Build.maximum = 170001
        }
        $manifest | Add-Member -NotePropertyName compatibilityEvidence -NotePropertyValue @(
            [pscustomobject]@{
                gameBuild = '170001'
                officialArcDpsSha256 = (Get-FileHash -LiteralPath $officialPath -Algorithm SHA256).Hash
                ownedExtensionSha256 = (Get-FileHash -LiteralPath $extensionPath -Algorithm SHA256).Hash
                companionProtocol = 2
            }
        ) -Force
        Write-TestSignedPatcher2Manifest -Manifest $manifest -Path $manifestPath
        $statePath = Join-Path $caseRoot 'compatibility.json'
        Write-GW2CitadelPatcher2State -Path $statePath -Decisions (New-GW2CitadelUnknownBuildDecisions -GameBuild '170001') | Out-Null

        Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -Patcher2ManifestPath $manifestPath -Patcher2SignaturePath "$manifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $caseRoot 'updater') -GameBuild '170001' -OfficialGameBuild '170001' -GamePath $gameRoot -InstallRoot $installRoot -CompatibilityStatePath $statePath -InstalledArcVersion 'current-version' -InstalledArcMd5 'current-md5' -MetadataAction { [pscustomobject]@{ Version = 'current-version'; Md5 = 'current-md5' } } | Out-Null

        $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
        @($state.PSObject.Properties.Name | Where-Object { $_ -in @('gw2Build', 'officialArcDps', 'extension', 'companionProtocol', 'mumbleLink', 'apiCache', 'recognitionData', 'reportSchema') }).Count | Should Be 8
        $state.gw2Build.observedVersion | Should Be '170001'
        foreach ($name in @('gw2Build', 'officialArcDps', 'extension', 'companionProtocol')) {
            $state.$name.state | Should Be 'Compatible'
            $state.$name.canRun | Should Be $true
        }
    }
}

Describe 'Patcher 2 authoritative production-entry GW2 build observation' {
    BeforeEach {
        Mock Invoke-WebRequest {
            if ([string]$Uri -ceq 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.version') {
                return [pscustomobject]@{ Content = 'current-version' }
            }
            if ([string]$Uri -ceq 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.md5sum') {
                return [pscustomobject]@{ Content = 'current-md5' }
            }
            throw "Unexpected network request in production-entry test: $Uri"
        }
    }

    It 'promotes exact signed evidence from the numeric official build returned at the real production entry' {
        $case = New-TestProductionEntryPatcher2Case -Name 'entry-exact-build'
        Write-GW2CitadelPatcher2State -Path $case.StatePath -Decisions (New-GW2CitadelUnknownBuildDecisions) | Out-Null
        Mock Invoke-RestMethod { [pscustomobject]@{ id = 170001 } }

        Invoke-TestProductionEntryPatcher2Check -Case $case

        $state = Get-Content -LiteralPath $case.StatePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be '170001'
        $state.gw2Build.state | Should Be 'Compatible'
        $state.extension.state | Should Be 'Compatible'
        $state.extension.canRun | Should Be $true
    }

    It 'replaces prior authorization with Pending when the official build changes' {
        $case = New-TestProductionEntryPatcher2Case -Name 'entry-changed-build'
        Write-GW2CitadelPatcher2State -Path $case.StatePath -Decisions (New-TestPatcher2Decisions -GameBuild '170001' -Compatible) | Out-Null
        Mock Invoke-RestMethod { [pscustomobject]@{ id = 170002 } }

        Invoke-TestProductionEntryPatcher2Check -Case $case

        $state = Get-Content -LiteralPath $case.StatePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be '170002'
        $state.gw2Build.state | Should Be 'Pending'
        $state.extension.state | Should Be 'Pending'
        $state.extension.canRun | Should Be $false
    }

    It 'fails closed without stale authorization when the official response is malformed' {
        $case = New-TestProductionEntryPatcher2Case -Name 'entry-malformed-build'
        Write-GW2CitadelPatcher2State -Path $case.StatePath -Decisions (New-TestPatcher2Decisions -GameBuild '170001' -Compatible) | Out-Null
        Mock Invoke-RestMethod { [pscustomobject]@{ id = '1, 0, 0, 1' } }

        Invoke-TestProductionEntryPatcher2Check -Case $case

        $state = Get-Content -LiteralPath $case.StatePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be 'unknown'
        $state.gw2Build.state | Should Be 'Pending'
        $state.extension.state | Should Be 'Pending'
        $state.extension.canRun | Should Be $false
    }

    It 'fails closed without stale authorization when the official build endpoint is offline' {
        $case = New-TestProductionEntryPatcher2Case -Name 'entry-offline-build'
        Write-GW2CitadelPatcher2State -Path $case.StatePath -Decisions (New-TestPatcher2Decisions -GameBuild '170001' -Compatible) | Out-Null
        Mock Invoke-RestMethod { throw 'simulated official build endpoint outage' }

        Invoke-TestProductionEntryPatcher2Check -Case $case

        $state = Get-Content -LiteralPath $case.StatePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be 'unknown'
        $state.gw2Build.state | Should Be 'Pending'
        $state.extension.state | Should Be 'Pending'
        $state.extension.canRun | Should Be $false
    }

    It 'keeps same-build authorization unchanged across repeated production-entry checks' {
        $case = New-TestProductionEntryPatcher2Case -Name 'entry-same-build-periodic'
        Write-GW2CitadelPatcher2State -Path $case.StatePath -Decisions (New-TestPatcher2Decisions -GameBuild '170001' -Compatible) | Out-Null
        Mock Invoke-RestMethod { [pscustomobject]@{ id = 170001 } }

        Invoke-TestProductionEntryPatcher2Check -Case $case
        Invoke-TestProductionEntryPatcher2Check -Case $case

        $state = Get-Content -LiteralPath $case.StatePath -Raw | ConvertFrom-Json
        $state.gw2Build.observedVersion | Should Be '170001'
        $state.gw2Build.state | Should Be 'Compatible'
        $state.extension.state | Should Be 'Compatible'
        $state.extension.canRun | Should Be $true
    }
}

Describe 'Visible marker preview manifest trust boundary' {
    It 'accepts release feeds from the studio and rejects the former publisher path' {
        $feedPath = 'GW2Citadel/releases/latest/download/GW2Citadel-visible-marker-preview.json'
        (Test-GW2CitadelRepositoryUrl -Url "https://github.com/Silly-Rabbit-Games-Studio/$feedPath") | Should Be $true
        (Test-GW2CitadelRepositoryUrl -Url "https://github.com/gameforgecollective/$feedPath") | Should Be $false
    }

    It 'loads as a library from an arbitrary caller directory' {
        $command = ". '$repairScript' -LibraryMode; if (-not (Get-Command Test-GW2CitadelManifest -ErrorAction SilentlyContinue)) { exit 9 }"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $command

        $LASTEXITCODE | Should Be 0
    }

    It 'accepts only the fixed Silly Rabbit Games Studio repository and 64-character artifact hashes' {
        $manifest = New-TestStudioManifest -Path $previewManifestPath

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $true
        $manifest.repositoryOrigin | Should Be 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
        foreach ($artifact in $manifest.release.artifacts) {
            $artifact.sha256 | Should Match '^[A-Fa-f0-9]{64}$'
        }
    }

    It 'rejects arbitrary update URL replacement' {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
        $manifest.release.downloadUrl = 'https://example.invalid/owned.zip'

        { Assert-GW2CitadelManifest -Manifest $manifest } | Should Throw
    }

    It 'rejects a GitHub lookalike origin and malformed hashes' {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
        $manifest.repositoryOrigin = 'https://github.com.evil.invalid/Silly-Rabbit-Games-Studio/GW2Citadel'
        $manifest.release.artifacts[0].sha256 = 'abc'

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $false
    }

    It 'rejects nonstandard HTTPS ports even on the exact GitHub host and path' {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
        $manifest.updateFeedUrl = 'https://github.com:444/Silly-Rabbit-Games-Studio/GW2Citadel/releases/latest/download/manifest.json'

        (Test-GW2CitadelManifest -Manifest $manifest) | Should Be $false
        (Test-GW2CitadelRepositoryUrl -Url 'https://github.com:444/Silly-Rabbit-Games-Studio/GW2Citadel/releases') | Should Be $false
    }

    It 'verifies the detached signature with the pinned preview public key and rejects tampering' {
        $original = Copy-TestSignedCheckoutManifest -Path $previewManifestPath -DestinationRoot $TestDrive
        $signaturePath = "$original.sig"
        (Test-GW2CitadelManifestSignature -ManifestPath $original -SignaturePath $signaturePath -PublicKeyPath $publicSigningKeyPath) | Should Be $true

        $tampered = Join-Path $TestDrive 'tampered-manifest.json'
        [IO.File]::WriteAllBytes($tampered, [IO.File]::ReadAllBytes($original) + [byte[]](32))
        { Assert-GW2CitadelManifestSignature -ManifestPath $tampered -SignaturePath $signaturePath -PublicKeyPath $publicSigningKeyPath } | Should Throw
        { Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath (Join-Path $TestDrive 'missing.sig') -PublicKeyPath $publicSigningKeyPath } | Should Throw
    }

    It 'accepts only safe manifest-defined target scopes and relative paths for all eight components' {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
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

    It 'matches the local preview ZIP digest and validates every extracted package file' -Skip:$LegacySignedPreviewUnavailable {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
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

    It 'binds the requested package version into the published assembly informational version' {
        $version = '0.2.0-preview.77'
        $publish = Join-Path $TestDrive 'version-publish'
        & dotnet publish (Join-Path $repoRoot 'src\GW2Citadel\GW2Citadel.csproj') -c Release -r win-x64 --self-contained false -o $publish --nologo "/p:Version=$version" "/p:InformationalVersion=$version" | Out-Null
        $LASTEXITCODE | Should Be 0

        { Assert-GW2CitadelBinaryInformationalVersion -AssemblyPath (Join-Path $publish 'GW2Citadel.dll') -ExpectedVersion $version } | Should Not Throw
        { Assert-GW2CitadelBinaryInformationalVersion -AssemblyPath (Join-Path $publish 'GW2Citadel.dll') -ExpectedVersion '0.2.0-preview.76' } | Should Throw
    }

    It 'rejects path-shaped versions before cleaning any artifact directory' {
        foreach ($unsafeVersion in @('.', '..\preview')) {
            $caseRoot = Join-Path $TestDrive ('unsafe-version-' + [guid]::NewGuid().ToString('N'))
            $scriptRoot = Join-Path $caseRoot 'scripts'
            $publishSentinel = Join-Path $caseRoot 'artifacts\publish\keep.txt'
            $previewSentinel = Join-Path $caseRoot 'artifacts\preview\keep.txt'
            New-Item -ItemType Directory -Path $scriptRoot, (Split-Path -Parent $publishSentinel), (Split-Path -Parent $previewSentinel) -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $repoRoot 'scripts\Build-VisibleMarkerPreview.ps1') -Destination (Join-Path $scriptRoot 'Build-VisibleMarkerPreview.ps1')
            Set-Content -LiteralPath $publishSentinel -Value 'keep publish'
            Set-Content -LiteralPath $previewSentinel -Value 'keep preview'

            $output = @()
            try {
                $output = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $scriptRoot 'Build-VisibleMarkerPreview.ps1') -Version $unsafeVersion 2>&1)
            }
            catch { $output += $_.Exception.Message }

            $LASTEXITCODE | Should Not Be 0
            ($output -join "`n") | Should Match 'supported version|version token'
            (Get-Content -LiteralPath $publishSentinel -Raw).Trim() | Should Be 'keep publish'
            (Get-Content -LiteralPath $previewSentinel -Raw).Trim() | Should Be 'keep preview'
        }
    }

    It 'rejects reparse-point artifact parents before recursive cleanup' {
        foreach ($parentName in @('publish', 'preview')) {
            $caseRoot = Join-Path $TestDrive ("reparse-cleanup-$parentName-" + [guid]::NewGuid().ToString('N'))
            $scriptRoot = Join-Path $caseRoot 'scripts'
            $artifactRoot = Join-Path $caseRoot 'artifacts'
            $externalRoot = Join-Path $caseRoot "external-$parentName"
            New-Item -ItemType Directory -Path $scriptRoot, $artifactRoot, $externalRoot -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $repoRoot 'scripts\Build-VisibleMarkerPreview.ps1') -Destination (Join-Path $scriptRoot 'Build-VisibleMarkerPreview.ps1')
            New-Item -ItemType Junction -Path (Join-Path $artifactRoot $parentName) -Target $externalRoot | Out-Null

            $version = '0.2.0-preview.77'
            $cleanupLeaf = if ($parentName -ceq 'publish') { $version } else { "GW2Citadel-Visible-Marker-Mirror-v$version" }
            $sentinel = Join-Path (Join-Path $externalRoot $cleanupLeaf) 'keep.txt'
            New-Item -ItemType Directory -Path (Split-Path -Parent $sentinel) -Force | Out-Null
            Set-Content -LiteralPath $sentinel -Value 'keep external'

            $output = @()
            try {
                $output = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $scriptRoot 'Build-VisibleMarkerPreview.ps1') -Version $version 2>&1)
            }
            catch { $output += $_.Exception.Message }

            $LASTEXITCODE | Should Not Be 0
            ($output -join "`n") | Should Match 'reparse'
            (Get-Content -LiteralPath $sentinel -Raw).Trim() | Should Be 'keep external'
        }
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
            downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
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
            downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.0-preview.3/GW2Citadel-preview.zip'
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
            downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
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
            downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.0-preview.4/GW2Citadel-preview.zip'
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

    It 'installs an extracted hash-verified package with a recoverable backup and cache repair' -Skip:$LegacySignedPreviewUnavailable {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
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

    It 'installs a pending Citadel plan only in a closed-process window' -Skip:$LegacySignedPreviewUnavailable {
        $manifest = New-TestStudioManifest -Path $previewManifestPath
        $artifact = $manifest.release.artifacts[0]
        $archive = Join-Path $repoRoot $artifact.localPath
        $plan = Join-Path $TestDrive 'pending-update.json'
        [ordered]@{
            packagePath = $archive
            packageSha256 = $artifact.sha256
            version = $manifest.release.version
        } | ConvertTo-Json | Set-Content -LiteralPath $plan -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-refused') -RunningProcessNames @('GW2Citadel') } | Should Throw
        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-unsigned') -RunningProcessNames @() } | Should Throw
        [ordered]@{
            packagePath = $archive
            packageSha256 = $artifact.sha256
            version = $manifest.release.version
            manifestPath = $previewManifestPath
            signaturePath = "$previewManifestPath.sig"
            providerEntries = @()
        } | ConvertTo-Json | Set-Content -LiteralPath $plan -Encoding UTF8
        { Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion $manifest.release.version -InstallRoot (Join-Path $TestDrive 'pending-downgrade') -DataRoot (Join-Path $TestDrive 'pending-data') -RunningProcessNames @() } | Should Throw
        $result = Install-GW2CitadelPendingUpdate -PendingPlanPath $plan -CurrentVersion '0.2.0-preview.4' -InstallRoot (Join-Path $TestDrive 'pending-install') -DataRoot (Join-Path $TestDrive 'pending-data') -RunningProcessNames @()

        $result.Status | Should Be 'Installed'
        (Test-Path -LiteralPath $plan) | Should Be $false
        $lastResult = Get-Content -LiteralPath (Join-Path $TestDrive 'last-update-result.json') -Raw | ConvertFrom-Json
        $lastResult.kind | Should Be 'Installed'
        $lastResult.acknowledged | Should Be $false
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
            { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -DataRoot $dataRoot -RunningProcessNames @() } | Should Throw
        }
        finally { $locked.Dispose() }

        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'old application'
        (Get-Content -LiteralPath (Join-Path $providers 'bridge.dll') -Raw).Trim() | Should Be 'old bridge'
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 0
        (Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Raw).Trim() | Should Be 'old cache'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $TestDrive 'arc-observation-state.json')) | Should Be $false
        $retry = Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -DataRoot $dataRoot -RunningProcessNames @()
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

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $install -DataRoot $dataRoot -RunningProcessNames @() } | Should Throw

        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'old application'
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 0
        (Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Raw).Trim() | Should Be 'old cache'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
        $rollbackResult = Get-Content -LiteralPath (Join-Path $TestDrive 'last-update-result.json') -Raw | ConvertFrom-Json
        $rollbackResult.kind | Should Be 'RolledBack'
        $rollbackResult.acknowledged | Should Be $false
    }
}

Describe 'Crash-safe updater recovery basics' {
    It 'rejects a malformed recovery journal before restoring any target' {
        $trustedRoot = Join-Path $TestDrive 'journal-trusted'
        $backupRoot = Join-Path $trustedRoot 'backups'
        $planRoot = Join-Path $trustedRoot 'plans'
        $firstTarget = Join-Path $trustedRoot 'first.txt'
        $outsideTarget = Join-Path $TestDrive 'journal-outside.txt'
        $firstBackup = Join-Path $backupRoot 'first-backup.txt'
        $planPath = Join-Path $planRoot 'pending-update.json'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        New-Item -ItemType Directory -Path $backupRoot, $planRoot -Force | Out-Null
        Set-Content -LiteralPath $firstTarget -Value 'partial replacement'
        Set-Content -LiteralPath $outsideTarget -Value 'must remain untouched'
        Set-Content -LiteralPath $firstBackup -Value 'original first value'
        Set-Content -LiteralPath $planPath -Value '{}'
        [ordered]@{
            schemaVersion = 2; transactionId = '0123456789abcdef0123456789abcdef'; status = 'Prepared'
            trustedRoots = @($trustedRoot); backupRoot = $backupRoot; backupPath = $backupRoot
            planRoot = $planRoot; pendingPlanPath = $planPath
            entries = @(
                [ordered]@{ target = $firstTarget; existed = $true; isDirectory = $false; backup = $firstBackup },
                [ordered]@{ target = $outsideTarget; existed = $true; isDirectory = $false; backup = $firstBackup }
            )
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $journalPath -Encoding UTF8

        { Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath } | Should Throw

        (Get-Content -LiteralPath $firstTarget -Raw).Trim() | Should Be 'partial replacement'
        (Get-Content -LiteralPath $outsideTarget -Raw).Trim() | Should Be 'must remain untouched'
    }

    It 'persists a durable write-ahead journal before mutation and recovers an interrupted transaction' {
        $target = Join-Path $TestDrive 'recover-target.txt'
        $backupRoot = Join-Path $TestDrive 'recover-backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        Set-Content -LiteralPath $target -Value 'before crash'

        $journal = New-GW2CitadelCoordinatedInstallJournal -Targets @($target) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $backupRoot

        (Test-Path -LiteralPath $journalPath -PathType Leaf) | Should Be $true
        (Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json).status | Should Be 'Prepared'
        Set-Content -LiteralPath $target -Value 'partial mutation'

        $recovery = Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $backupRoot -AuthorizedTargets @($target) -RunningProcessNames @() -ProcessIdentityAction { @() }

        $recovery.Status | Should Be 'Recovered'
        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'before crash'
        (Test-Path -LiteralPath $journalPath) | Should Be $false
        $journal.Status | Should Be 'Prepared'
        (Get-Content -LiteralPath (Join-Path $backupRoot 'last-update-result.json') -Raw | ConvertFrom-Json).kind | Should Be 'RolledBack'
    }

    It 'does not restore an incomplete transaction while Guild Wars 2 is active' {
        $target = Join-Path $TestDrive 'active-game-recovery-target.txt'
        $updaterRoot = Join-Path $TestDrive 'active-game-updater'
        $backupRoot = Join-Path $updaterRoot 'backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        Set-Content -LiteralPath $target -Value 'before crash'
        New-GW2CitadelCoordinatedInstallJournal -Targets @($target) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $updaterRoot | Out-Null
        Set-Content -LiteralPath $target -Value 'partial mutation'

        $message = ''
        try {
            Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $updaterRoot -AuthorizedTargets @($target) -RunningProcessNames @('Gw2-64') | Out-Null
        }
        catch { $message = $_.Exception.Message }

        $message | Should Match 'Close the Guild Wars 2 launcher'
        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'partial mutation'
        (Test-Path -LiteralPath $journalPath -PathType Leaf) | Should Be $true
    }

    It 'rejects corrupted backup bytes before replacing a live target' {
        $target = Join-Path $TestDrive 'corrupt-backup-target.txt'
        $updaterRoot = Join-Path $TestDrive 'corrupt-backup-updater'
        $backupRoot = Join-Path $updaterRoot 'backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        Set-Content -LiteralPath $target -Value 'trusted original'
        New-GW2CitadelCoordinatedInstallJournal -Targets @($target) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $updaterRoot | Out-Null
        Set-Content -LiteralPath $target -Value 'partial mutation'
        $persisted = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
        Set-Content -LiteralPath $persisted.Entries[0].Backup -Value 'corrupted backup'

        $message = ''
        try {
            Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $updaterRoot -AuthorizedTargets @($target) -RunningProcessNames @() -ProcessIdentityAction { @() } | Out-Null
        }
        catch { $message = $_.Exception.Message }

        $message | Should Match 'backup.*integrity|integrity.*backup'
        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'partial mutation'
    }

    It 'rejects duplicate journal entries before restoring the first target' {
        $target = Join-Path $TestDrive 'duplicate-journal-target.txt'
        $backupRoot = Join-Path $TestDrive 'duplicate-journal-backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        Set-Content -LiteralPath $target -Value 'original'
        $journal = New-GW2CitadelCoordinatedInstallJournal -Targets @($target) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $backupRoot
        Set-Content -LiteralPath $target -Value 'partial replacement'
        $persisted = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
        $persisted.Entries = @($persisted.Entries[0], $persisted.Entries[0])
        $persisted | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $journalPath -Encoding UTF8

        { Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $TestDrive -DataRoot (Join-Path $TestDrive 'data') -UpdaterRoot $backupRoot } | Should Throw

        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'partial replacement'
    }
}

Describe 'Crash-safe updater backup-root trust boundary' {
    It 'rejects a journal that broadens its backup root before restoring any target' {
        $installRoot = Join-Path $TestDrive 'backup-root-install'
        $dataRoot = Join-Path $TestDrive 'backup-root-data'
        $updaterRoot = Join-Path $TestDrive 'backup-root-updater'
        $backupRoot = Join-Path $updaterRoot 'backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        $target = Join-Path $installRoot 'GW2Citadel.dll'
        New-Item -ItemType Directory -Path $installRoot, $dataRoot -Force | Out-Null
        Set-Content -LiteralPath $target -Value 'original'
        New-GW2CitadelCoordinatedInstallJournal -Targets @($target) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $updaterRoot | Out-Null
        Set-Content -LiteralPath $target -Value 'partial replacement'

        $attackerBackupRoot = Join-Path $TestDrive 'attacker-backups'
        New-Item -ItemType Directory -Path $attackerBackupRoot -Force | Out-Null
        $attackerBackup = Join-Path $attackerBackupRoot 'payload.bin'
        Set-Content -LiteralPath $attackerBackup -Value 'attacker payload'
        $persisted = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
        $persisted.BackupRoot = [IO.Path]::GetFullPath([string]$TestDrive)
        $persisted.BackupPath = $attackerBackupRoot
        $persisted.Entries[0].Backup = $attackerBackup
        $persisted | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $journalPath -Encoding UTF8

        { Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $updaterRoot } | Should Throw

        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'partial replacement'
    }
}

Describe 'Crash-safe updater target-root trust boundary' {
    It 'rejects a corrupt journal target outside all approved roots before deleting anything' {
        $trustedInstall = Join-Path $TestDrive 'trusted-install'
        $trustedData = Join-Path $TestDrive 'trusted-data'
        $updaterRoot = Join-Path $TestDrive 'trusted-updater'
        $backupRoot = Join-Path $updaterRoot 'backups'
        $transactionBackup = Join-Path $backupRoot 'coordinated-corrupt'
        $outside = Join-Path $TestDrive 'outside-keep.txt'
        New-Item -ItemType Directory -Path $trustedInstall, $trustedData, $transactionBackup -Force | Out-Null
        Set-Content -LiteralPath $outside -Value 'keep'
        $backup = Join-Path $transactionBackup 'entry'
        Set-Content -LiteralPath $backup -Value 'attacker backup'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        [ordered]@{
            SchemaVersion = 1; Status = 'Prepared'; BackupPath = $transactionBackup
            JournalPath = $journalPath; UpdaterRoot = $updaterRoot; InstallRoot = $trustedInstall; DataRoot = $trustedData
            Entries = @([ordered]@{ Target = $outside; Existed = $true; IsDirectory = $false; Backup = $backup })
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $journalPath -Encoding UTF8

        { Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $trustedInstall -DataRoot $trustedData -UpdaterRoot $updaterRoot } | Should Throw

        (Get-Content -LiteralPath $outside -Raw).Trim() | Should Be 'keep'
    }

    It 'rejects a protected or merely root-contained recovery target outside the exact signed plan' {
        $installRoot = Join-Path $TestDrive 'exact-recovery-install'
        $dataRoot = Join-Path $TestDrive 'exact-recovery-data'
        $updaterRoot = Join-Path $TestDrive 'exact-recovery-updater'
        $backupRoot = Join-Path $updaterRoot 'backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        $authorizedTarget = Join-Path $installRoot 'GW2Citadel.dll'
        $protectedTarget = Join-Path $installRoot 'Gw2-64.exe'
        New-Item -ItemType Directory -Path $installRoot, $dataRoot | Out-Null
        Set-Content -LiteralPath $authorizedTarget -Value 'authorized original'
        Set-Content -LiteralPath $protectedTarget -Value 'protected bytes'
        New-GW2CitadelCoordinatedInstallJournal -Targets @($authorizedTarget) -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $updaterRoot | Out-Null
        Set-Content -LiteralPath $authorizedTarget -Value 'partial mutation'
        $persisted = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
        $persisted.Entries[0].Target = $protectedTarget
        $persisted | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $journalPath -Encoding UTF8

        $message = ''
        try {
            Recover-GW2CitadelIncompleteTransaction -JournalPath $journalPath -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $updaterRoot -AuthorizedTargets @($authorizedTarget) -RunningProcessNames @() -ProcessIdentityAction { @() } | Out-Null
        }
        catch { $message = $_.Exception.Message }

        $message | Should Match 'exactly authorized|protected'
        (Get-Content -LiteralPath $protectedTarget -Raw).Trim() | Should Be 'protected bytes'
        (Get-Content -LiteralPath $authorizedTarget -Raw).Trim() | Should Be 'partial mutation'
    }
}

Describe 'Crash-safe updater immutable plans' {
    It 'writes pending plans once and never replaces an exact coordinated eight-provider transaction' {
        $planPath = Join-Path $TestDrive 'immutable-plan.json'
        $entries = @($script:RequiredCompatibilityComponents | ForEach-Object {
            [ordered]@{ name = $_; stagedPath = "stage\$_.bin"; targetPath = "target\$_.bin"; sha256 = ('A' * 64) }
        })
        $coordinated = [ordered]@{ version = '0.2.0-preview.6'; packagePath = $null; providerEntries = $entries }
        $replacement = [ordered]@{ version = '0.2.0-preview.6'; packagePath = 'later.zip'; providerEntries = @() }

        (Write-GW2CitadelPendingPlanOnce -Path $planPath -Plan $coordinated).Status | Should Be 'Written'
        $before = [IO.File]::ReadAllBytes($planPath)
        (Write-GW2CitadelPendingPlanOnce -Path $planPath -Plan $replacement).Status | Should Be 'Existing'

        [Convert]::ToBase64String([IO.File]::ReadAllBytes($planPath)) | Should Be ([Convert]::ToBase64String($before))
        @((Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json).providerEntries).Count | Should Be 8
    }

    It 'refuses eight unique provider entries unless their names are the exact coordinated set' {
        $planPath = Join-Path $TestDrive 'wrong-eight-plan.json'
        $entries = @($script:RequiredCompatibilityComponents | ForEach-Object {
            [ordered]@{ name = $_; stagedPath = "stage\$_.bin"; targetPath = "target\$_.bin"; sha256 = ('A' * 64) }
        })
        $entries[-1].name = 'unexpectedComponent'
        $plan = [ordered]@{ version = '0.2.0-preview.6'; packagePath = $null; providerEntries = $entries }

        { Write-GW2CitadelPendingPlanOnce -Path $planPath -Plan $plan } | Should Throw

        (Test-Path -LiteralPath $planPath) | Should Be $false
    }

    It 'binds recovery to the original game build and signed compatibility-set identity' {
        $updaterRoot = Join-Path $TestDrive 'identity-bound-updater'
        $installRoot = Join-Path $TestDrive 'identity-bound-install'
        $dataRoot = Join-Path $TestDrive 'identity-bound-data'
        $planPath = Join-Path $updaterRoot 'pending-update.json'
        New-Item -ItemType Directory -Path $updaterRoot, $installRoot, $dataRoot | Out-Null
        [ordered]@{
            version = '0.2.0-preview.6'
            gameBuild = 'signed-build'
            compatibilitySetId = 'signed-set'
            providerEntries = @()
        } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $planPath -Encoding UTF8
        $journal = [pscustomobject]@{
            PendingPlanPath = $planPath
            PendingPlanSha256 = (Get-FileHash $planPath -Algorithm SHA256).Hash
            GameBuild = 'different-build'
            CompatibilitySetId = 'signed-set'
            GameRoot = $null
        }

        { Get-GW2CitadelAuthorizedRecoveryTargets -Journal $journal -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $updaterRoot -PublicKeyPath $publicSigningKeyPath } | Should Throw
    }
}

Describe 'Crash-safe updater process and archive safety' {
    It 'uses a cross-process app-install mutex and rechecks live process identity at commit time' {
        $lockPath = Join-Path $TestDrive 'app-install.lock'
        $first = Enter-GW2CitadelAppInstallMutex -LockPath $lockPath
        try {
            (Enter-GW2CitadelAppInstallMutex -LockPath $lockPath) | Should BeNullOrEmpty
        }
        finally { $first.Dispose() }

        $staged = Join-Path $TestDrive 'fresh-check-stage.bin'
        $target = Join-Path $TestDrive 'fresh-check-target.bin'
        Set-Content -LiteralPath $staged -Value 'new'
        Set-Content -LiteralPath $target -Value 'old'
        $entry = [pscustomobject]@{ stagedPath = $staged; targetPath = $target; sha256 = (Get-FileHash $staged -Algorithm SHA256).Hash }

        { Install-GW2CitadelProviderSet -Entries @($entry) -BackupRoot (Join-Path $TestDrive 'fresh-check-backup') -RunningProcessNames @() -ProcessIdentityAction { @('Gw2-64') } } | Should Throw
        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'old'
    }

    It 'rechecks process identity immediately before every provider replacement' {
        $staged = Join-Path $TestDrive 'multi-stage'
        $targets = Join-Path $TestDrive 'multi-target'
        New-Item -ItemType Directory -Path $staged, $targets | Out-Null
        foreach ($name in @('first.bin', 'second.bin')) {
            Set-Content -LiteralPath (Join-Path $staged $name) -Value "new-$name"
            Set-Content -LiteralPath (Join-Path $targets $name) -Value "old-$name"
        }
        $entries = @('first.bin', 'second.bin') | ForEach-Object {
            [pscustomobject]@{ stagedPath = (Join-Path $staged $_); targetPath = (Join-Path $targets $_); sha256 = (Get-FileHash (Join-Path $staged $_) -Algorithm SHA256).Hash }
        }
        $script:identityChecks = 0

        { Install-GW2CitadelProviderSet -Entries $entries -BackupRoot (Join-Path $TestDrive 'multi-backup') -RunningProcessNames @() -ProcessIdentityAction {
            $script:identityChecks++
            if ($script:identityChecks -ge 3) { @('Gw2-64') } else { @() }
        } } | Should Throw

        (Get-Content -LiteralPath (Join-Path $targets 'first.bin') -Raw).Trim() | Should Be 'old-first.bin'
        (Get-Content -LiteralPath (Join-Path $targets 'second.bin') -Raw).Trim() | Should Be 'old-second.bin'
        $script:identityChecks | Should BeGreaterThan 2
    }

    It 'expands only a private verified archive snapshot even if the original archive changes' {
        $payload = Join-Path $TestDrive 'snapshot-payload'
        $install = Join-Path $TestDrive 'snapshot-install'
        New-Item -ItemType Directory -Path $payload | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'verified payload'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{ schemaVersion = 1; version = '0.2.0-preview.6'; files = $files } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $TestDrive 'snapshot.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive
        $expected = (Get-FileHash $archive -Algorithm SHA256).Hash
        $script:archiveToTamper = $archive
        $script:privateWriteBlocked = $false

        $result = Install-GW2CitadelStagedPackage -PackagePath $archive -ExpectedPackageSha256 $expected -InstallRoot $install -BackupRoot (Join-Path $TestDrive 'snapshot-backup') -RunningProcessNames @() -BeforeExpansionAction {
            param($privateArchive)
            Set-Content -LiteralPath $script:archiveToTamper -Value 'attacker replaced original'
            try {
                $writer = [IO.File]::Open($privateArchive, [IO.FileMode]::Open, [IO.FileAccess]::Write, [IO.FileShare]::None)
                $writer.Dispose()
            }
            catch { $script:privateWriteBlocked = $true }
        }

        $result.Status | Should Be 'Installed'
        $script:privateWriteBlocked | Should Be $true
        (Get-Content -LiteralPath (Join-Path $install 'GW2Citadel.dll') -Raw).Trim() | Should Be 'verified payload'
    }

    It 'records successful plan consumption before best-effort deletion' {
        $planPath = Join-Path $TestDrive 'consumed-plan.json'
        Set-Content -LiteralPath $planPath -Value '{"transactionId":"one"}' -Encoding UTF8
        $lock = [IO.File]::Open($planPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        try {
            Complete-GW2CitadelPendingPlan -Path $planPath
            (Test-GW2CitadelPendingPlanConsumed -Path $planPath) | Should Be $true
            (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
        }
        finally { $lock.Dispose() }
    }

    It 'derives the journal and mutex root from a custom pending-plan path' -Skip:$LegacySignedPreviewUnavailable {
        $customUpdaterRoot = Join-Path $TestDrive 'custom-plan-updater'
        $legacyDefaultRoot = Join-Path $TestDrive 'legacy-default-updater'
        $installRoot = Join-Path $TestDrive 'custom-plan-install'
        $dataRoot = Join-Path $TestDrive 'custom-plan-data'
        $backupRoot = Join-Path $customUpdaterRoot 'backups'
        $journalPath = Join-Path $backupRoot 'active-transaction.json'
        $planPath = Join-Path $customUpdaterRoot 'pending-update.json'
        New-Item -ItemType Directory -Path $customUpdaterRoot, $installRoot, $dataRoot, $legacyDefaultRoot | Out-Null
        $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath
        $packagePath = Join-Path $repoRoot ([string]$manifest.release.artifacts[0].localPath).Replace('/', '\')
        [ordered]@{
            version = $manifest.release.version
            packagePath = $packagePath
            packageSha256 = $manifest.release.artifacts[0].sha256
            manifestPath = $previewManifestPath
            signaturePath = "$previewManifestPath.sig"
            providerEntries = @()
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8
        $targets = @(Get-GW2CitadelStagedPackageTargets -PackagePath $packagePath -ExpectedPackageSha256 $manifest.release.artifacts[0].sha256 -InstallRoot $installRoot -DataRoot $dataRoot)
        $dllTarget = Join-Path $installRoot 'GW2Citadel.dll'
        Set-Content -LiteralPath $dllTarget -Value 'before crash'
        New-GW2CitadelCoordinatedInstallJournal -Targets $targets -BackupRoot $backupRoot -JournalPath $journalPath -InstallRoot $installRoot -DataRoot $dataRoot -UpdaterRoot $customUpdaterRoot -PendingPlanPath $planPath | Out-Null
        Set-Content -LiteralPath $dllTarget -Value 'partial mutation'
        Mock Get-GW2CitadelUpdaterRoot { $legacyDefaultRoot }

        $message = ''
        try {
            Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.4' -InstallRoot $installRoot -DataRoot $dataRoot -PublicKeyPath $publicSigningKeyPath -RunningProcessNames @() -ProcessIdentityAction {
                if (Test-Path -LiteralPath $journalPath) { @() } else { @('Gw2-64') }
            } | Out-Null
        }
        catch { $message = $_.Exception.Message }

        $message | Should Match 'Close the Guild Wars 2 launcher'
        (Get-Content -LiteralPath $dllTarget -Raw).Trim() | Should Be 'before crash'
        (Test-Path -LiteralPath $journalPath) | Should Be $false
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
        (Test-Path -LiteralPath (Join-Path $legacyDefaultRoot 'backups\active-transaction.json')) | Should Be $false
    }

    It 'rejects a noncanonical backup root that standalone recovery cannot discover' {
        $updaterRoot = Join-Path $TestDrive ('canonical-backup-' + [guid]::NewGuid().ToString('N'))
        $planPath = Join-Path $updaterRoot 'pending-update.json'
        $installRoot = Join-Path $TestDrive 'canonical-backup-install'
        $dataRoot = Join-Path $TestDrive 'canonical-backup-data'
        New-Item -ItemType Directory -Path $updaterRoot, $installRoot, $dataRoot -Force | Out-Null

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -BackupRoot (Join-Path $updaterRoot 'alternate-backups') -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() } } | Should Throw
    }

    It 'rejects a canonical backup directory that is a reparse point' {
        $caseRoot = Join-Path $TestDrive ('canonical-backup-reparse-' + [guid]::NewGuid().ToString('N'))
        $updaterRoot = Join-Path $caseRoot 'updater'
        $outsideRoot = Join-Path $caseRoot 'outside'
        $installRoot = Join-Path $caseRoot 'install'
        $dataRoot = Join-Path $caseRoot 'data'
        New-Item -ItemType Directory -Path $updaterRoot, $outsideRoot, $installRoot, $dataRoot -Force | Out-Null
        New-Item -ItemType Junction -Path (Join-Path $updaterRoot 'backups') -Target $outsideRoot | Out-Null
        $sentinel = Join-Path $outsideRoot 'keep.txt'
        Set-Content -LiteralPath $sentinel -Value 'keep external'

        { Install-GW2CitadelPendingUpdate -PendingPlanPath (Join-Path $updaterRoot 'pending-update.json') -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() } } | Should Throw

        (Get-Content -LiteralPath $sentinel -Raw).Trim() | Should Be 'keep external'
        (Test-Path -LiteralPath (Join-Path $outsideRoot 'active-transaction.json')) | Should Be $false
    }
}

Describe 'Crash-safe updater package and provider target ownership' {
    It 'rejects a package/provider hash conflict before the first target mutation' {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $payload = Join-Path $TestDrive 'overlap-payload'
        $installRoot = Join-Path $TestDrive 'overlap-install'
        $dataRoot = Join-Path $TestDrive 'overlap-data'
        $updaterRoot = Join-Path $TestDrive 'overlap-updater'
        New-Item -ItemType Directory -Path $payload, $installRoot, $dataRoot, $updaterRoot | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new package client'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{ schemaVersion = 1; files = $files } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $updaterRoot 'overlap.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive
        $target = Join-Path $installRoot 'GW2Citadel.dll'
        $stagedProvider = Join-Path $updaterRoot 'old-client.dll'
        Set-Content -LiteralPath $target -Value 'installed old client'
        Set-Content -LiteralPath $stagedProvider -Value 'staged old client'
        $planPath = Join-Path $updaterRoot 'pending-update.json'
        [ordered]@{
            version = '0.2.0-preview.6'
            packagePath = $archive
            packageSha256 = (Get-FileHash $archive -Algorithm SHA256).Hash
            manifestPath = 'test'
            signaturePath = 'test'
            providerEntries = @([ordered]@{
                name = 'citadelClient'
                stagedPath = $stagedProvider
                targetPath = $target
                sha256 = (Get-FileHash $stagedProvider -Algorithm SHA256).Hash
            })
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -BackupRoot (Join-Path $updaterRoot 'backups') -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() } } | Should Throw

        (Get-Content -LiteralPath $target -Raw).Trim() | Should Be 'installed old client'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
    }


    It 'rejects a conflicting package-provider cache-schema hash before the first target mutation' {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $payload = Join-Path $TestDrive 'schema-overlap-payload'
        $installRoot = Join-Path $TestDrive 'schema-overlap-install'
        $dataRoot = Join-Path $TestDrive 'schema-overlap-data'
        $updaterRoot = Join-Path $TestDrive 'schema-overlap-updater'
        New-Item -ItemType Directory -Path $payload, $installRoot, (Join-Path $dataRoot 'marker-cache'), $updaterRoot | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new package client'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{
            schemaVersion = 1
            files = $files
            cacheSchema = [ordered]@{ version = 1; disposablePaths = @('marker-cache\recognition') }
        } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $updaterRoot 'schema-overlap.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive

        $schemaTarget = Join-Path $dataRoot 'marker-cache\cache-schema.json'
        $stagedSchema = Join-Path $updaterRoot 'staged-schema.json'
        Set-Content -LiteralPath $schemaTarget -Value '{"schemaVersion":0,"owner":"installed"}'
        Set-Content -LiteralPath $stagedSchema -Value '{"schemaVersion":9,"owner":"staged-provider"}'
        $planPath = Join-Path $updaterRoot 'pending-update.json'
        [ordered]@{
            version = '0.2.0-preview.6'
            packagePath = $archive
            packageSha256 = (Get-FileHash $archive -Algorithm SHA256).Hash
            manifestPath = 'test'
            signaturePath = 'test'
            providerEntries = @([ordered]@{
                name = 'cacheSchema'
                stagedPath = $stagedSchema
                targetPath = $schemaTarget
                sha256 = (Get-FileHash $stagedSchema -Algorithm SHA256).Hash
            })
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8

        { Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() } } | Should Throw

        (Get-Content -LiteralPath $schemaTarget -Raw).Trim() | Should Be '{"schemaVersion":0,"owner":"installed"}'
        (Test-Path -LiteralPath $planPath -PathType Leaf) | Should Be $true
    }

    It 'defines signed recognition data as the owner below a disposable recognition-cache directory' {
        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $payload = Join-Path $TestDrive 'recognition-overlap-payload'
        $installRoot = Join-Path $TestDrive 'recognition-overlap-install'
        $dataRoot = Join-Path $TestDrive 'recognition-overlap-data'
        $updaterRoot = Join-Path $TestDrive 'recognition-overlap-updater'
        New-Item -ItemType Directory -Path $payload, $installRoot, (Join-Path $dataRoot 'marker-cache\recognition'), $updaterRoot | Out-Null
        Set-Content -LiteralPath (Join-Path $payload 'GW2Citadel.dll') -Value 'new package client'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash (Join-Path $payload 'GW2Citadel.dll') -Algorithm SHA256).Hash })
        [ordered]@{
            schemaVersion = 1
            files = $files
            cacheSchema = [ordered]@{ version = 1; disposablePaths = @('marker-cache\recognition') }
        } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payload 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $updaterRoot 'recognition-overlap.zip'
        Compress-Archive -Path (Join-Path $payload '*') -DestinationPath $archive

        $recognitionTarget = Join-Path $dataRoot 'marker-cache\recognition\approved.bin'
        $stagedRecognition = Join-Path $updaterRoot 'approved.bin'
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin') -Value 'disposable cache'
        Set-Content -LiteralPath $stagedRecognition -Value 'signed recognition data'
        $planPath = Join-Path $updaterRoot 'pending-update.json'
        [ordered]@{
            version = '0.2.0-preview.6'
            packagePath = $archive
            packageSha256 = (Get-FileHash $archive -Algorithm SHA256).Hash
            manifestPath = 'test'
            signaturePath = 'test'
            providerEntries = @([ordered]@{
                name = 'recognitionData'
                stagedPath = $stagedRecognition
                targetPath = $recognitionTarget
                sha256 = (Get-FileHash $stagedRecognition -Algorithm SHA256).Hash
            })
        } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $planPath -Encoding UTF8

        $result = Install-GW2CitadelPendingUpdate -PendingPlanPath $planPath -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() }

        $result.Status | Should Be 'Installed'
        (Get-Content -LiteralPath $recognitionTarget -Raw).Trim() | Should Be 'signed recognition data'
        (Test-Path -LiteralPath (Join-Path $dataRoot 'marker-cache\recognition\old.bin')) | Should Be $false
    }
}

Describe 'arcDPS and provider compatibility gate' {
    It 'keys staging by the signed full-set digest and selects the exact observed same-build set' {
        $sourceRoot = Join-Path $TestDrive 'digest-sources'
        New-Item -ItemType Directory -Path $sourceRoot | Out-Null
        $sources = @{}
        $components = @()
        foreach ($name in $script:RequiredCompatibilityComponents) {
            $path = Join-Path $sourceRoot "$name.bin"
            Set-TestCompatibilitySource -Name $name -Path $path -Text "observed-$name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash $path -Algorithm SHA256).Hash }
        }
        $matching = [pscustomobject]@{ gameBuild = 'same-build'; components = $components }
        $differentComponents = @($components | ForEach-Object { [pscustomobject]@{ name = $_.name; sha256 = $_.sha256 } })
        ($differentComponents | Where-Object name -eq 'healing').sha256 = ('9' * 64)
        $different = [pscustomobject]@{ gameBuild = 'same-build'; components = $differentComponents }

        $result = Invoke-GW2CitadelCompatibilityOrchestration -CompatibilitySets @($different, $matching) -GameBuild 'same-build' -ComponentSourcePaths $sources -StagingRoot (Join-Path $TestDrive 'digest-stage') -RunningProcessNames @()

        $result.Status | Should Be 'Staged'
        $result.SetId | Should Be (Get-GW2CitadelCompatibilitySetId -Set $matching)
        [IO.Path]::GetFileName($result.Path) | Should Be $result.SetId
        (Get-GW2CitadelCompatibilitySetId -Set $different) | Should Not Be $result.SetId
    }

    It 'enforces exact component scope paths rejects Windows aliases and validates x64 PE files where feasible' {
        (Test-GW2CitadelCompatibilityComponentTarget -Name 'bridge' -Scope 'game' -RelativePath 'arcdps_bridge.dll') | Should Be $true
        (Test-GW2CitadelCompatibilityComponentTarget -Name 'bridge' -Scope 'game' -RelativePath 'bin64\anything.dll') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2-64.exe.') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'Gw2.dat ') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'safe\folder.\payload.dll') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'safe.dll:payload') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'folder\CON.txt') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'aux\payload.bin') | Should Be $false
        (Test-GW2CitadelPeX64 -Path $knownBridgePayload) | Should Be $true
        (Test-GW2CitadelProviderBinary -Name 'bridge' -Path $knownBridgePayload) | Should Be $true
        (Test-GW2CitadelProviderBinary -Name 'arcDPS' -Path $knownBridgePayload) | Should Be $false
        $fakeDll = Join-Path $TestDrive 'fake-x64.dll'
        Set-Content -LiteralPath $fakeDll -Value 'not a PE image'
        (Test-GW2CitadelPeX64 -Path $fakeDll) | Should Be $false
    }

    It 'rejects alternate data streams device aliases and x64 DLLs without provider exports' {
        (Test-GW2CitadelManagedPath -RelativePath 'GW2Citadel.dll:shadow') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'CON') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'bin64\LPT1.dll') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'CON.foo.bar') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'NUL..txt') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'bin64\COM1.foo.bar') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath 'bin64\LPT1..dll') | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath "bin64\COM$([char]0x00B9).foo.bar") | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath "bin64\LPT$([char]0x00B2)..dll") | Should Be $false
        (Test-GW2CitadelManagedPath -RelativePath "COM$([char]0x00B3)") | Should Be $false
        (Test-GW2CitadelProviderBinary -Name 'bridge' -Path $knownBridgePayload) | Should Be $true

        $headerOnlyDll = Join-Path $TestDrive 'header-only-x64.dll'
        $bytes = [byte[]]::new(512)
        $bytes[0] = 0x4d; $bytes[1] = 0x5a
        [BitConverter]::GetBytes([int]0x80).CopyTo($bytes, 0x3c)
        $bytes[0x80] = 0x50; $bytes[0x81] = 0x45
        [BitConverter]::GetBytes([uint16]0x8664).CopyTo($bytes, 0x84)
        [BitConverter]::GetBytes([uint16]1).CopyTo($bytes, 0x86)
        [BitConverter]::GetBytes([uint16]0xF0).CopyTo($bytes, 0x94)
        [BitConverter]::GetBytes([uint16]0x2000).CopyTo($bytes, 0x96)
        [BitConverter]::GetBytes([uint16]0x20B).CopyTo($bytes, 0x98)
        [IO.File]::WriteAllBytes($headerOnlyDll, $bytes)

        (Test-GW2CitadelPeX64 -Path $headerOnlyDll) | Should Be $true
        (Test-GW2CitadelProviderBinary -Name 'bridge' -Path $headerOnlyDll) | Should Be $false
    }

    It 'applies provider binary policy by component even when invalid bytes use a bin extension' {
        $sourceRoot = Join-Path $TestDrive 'renamed-provider-policy'
        New-Item -ItemType Directory -Path $sourceRoot | Out-Null
        $sources = @{}
        $components = @()
        foreach ($name in $script:RequiredCompatibilityComponents) {
            $path = Join-Path $sourceRoot "$name.bin"
            Set-Content -LiteralPath $path -Value "not a PE image: $name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash $path -Algorithm SHA256).Hash }
        }
        $set = [pscustomobject]@{ gameBuild = 'renamed-provider-build'; components = $components }

        { Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot (Join-Path $TestDrive 'renamed-provider-stage') -RunningProcessNames @() } | Should Throw
    }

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
            Set-TestCompatibilitySource -Name $name -Path $path -Text "verified-$name"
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
            Set-TestCompatibilitySource -Name $name -Path $path -Text "verified-$name"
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
            Set-TestCompatibilitySource -Name $name -Path $path -Text "verified-$name"
            $sources[$name] = $path
            $components += [pscustomobject]@{ name = $name; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        }
        $set = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $components }
        $stage = Join-Path $TestDrive 'strict-idempotent-stage'
        $first = Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @()
        New-Item -ItemType Directory -Path (Join-Path $first.Path 'unexpected') | Out-Null

        { Stage-GW2CitadelCompatibilitySet -Set $set -SourcePaths $sources -StagingRoot $stage -RunningProcessNames @() } | Should Throw
    }

    It 'executes the signed production check path and leaves unlisted provider builds pending' -Skip:$LegacySignedPreviewUnavailable {
        $manifest = Get-GW2CitadelVerifiedManifest -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath
        $arc = Join-Path $TestDrive 'observed-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'unlisted arc build'

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $manifest.installedVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $TestDrive 'production-check') -GameBuild '1.2.3.4' -InstalledArcVersion 'old' -InstalledArcMd5 'old' -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $arc -Destination $destination }

        $result.ProviderStatus | Should Be 'arcDPS update found - compatibility pending'
        $result.PackageStatus | Should Be 'Current'
    }

    It 'uses the remote signed feed by default and polls official change metadata in production' -Skip:$LegacySignedPreviewUnavailable {
        $script:feedRequests = @()
        $script:metadataCalls = 0
        $feed = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/latest/download/GW2Citadel-visible-marker-preview.json'
        $downloadManifest = {
            param($uri, $destination)
            $script:feedRequests += $uri
            if ($uri -like '*.sig') { Copy-Item -LiteralPath "$previewManifestPath.sig" -Destination $destination }
            else { Copy-Item -LiteralPath $previewManifestPath -Destination $destination }
        }

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -PublicKeyPath $publicSigningKeyPath -UpdaterRoot (Join-Path $TestDrive 'remote-production-check') -InstalledArcVersion 'official-version' -InstalledArcMd5 'official-md5' -ManifestDownloadAction $downloadManifest -MetadataAction { $script:metadataCalls++; [pscustomobject]@{ Version = 'official-version'; Md5 = 'official-md5' } }

        $result.PackageStatus | Should Be 'Current'
        $result.ProviderStatus | Should Be 'Current'
        $script:feedRequests | Should Be @($feed, "$feed.sig")
        $script:metadataCalls | Should Be 1
    }

    It 'persists verified arcDPS observation state and real defaults avoid repeat DLL downloads' -Skip:$LegacySignedPreviewUnavailable {
        $updaterRoot = Join-Path $TestDrive 'durable-arc-state'
        $arc = Join-Path $TestDrive 'durable-observed-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'durable observed build'
        $arcHash = (Get-FileHash $arc -Algorithm SHA256).Hash
        $script:arcDownloads = 0
        $metadata = { [pscustomobject]@{ Version = '2026-08-09'; Md5 = 'observed-md5' } }
        $downloadArc = { param($uri, $destination) $script:arcDownloads++; Copy-Item -LiteralPath $arc -Destination $destination }

        $first = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction $metadata -ArcDownloadAction $downloadArc
        $second = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction $metadata -ArcDownloadAction $downloadArc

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
        { Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion $currentPreviewVersion -ManifestPath $previewManifestPath -SignaturePath "$previewManifestPath.sig" -PublicKeyPath $publicSigningKeyPath -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new-md5' } } -ArcDownloadAction { throw 'download failed' } } | Should Throw

        (Test-Path -LiteralPath (Join-Path $updaterRoot 'arc-observation-state.json')) | Should Be $false
    }

    It 'carries signed-manifest authorization into the production post-close package plan' -Skip:$LegacySignedPreviewUnavailable {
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

    It 'installs package first then stages the exact provider follow-up from deterministic state' {
        $caseRoot = Join-Path $TestDrive ('two-phase-' + [guid]::NewGuid().ToString('N'))
        $updaterRoot = Join-Path $caseRoot 'updater'
        $gameRoot = Join-Path $caseRoot 'game'
        $installRoot = Join-Path $caseRoot 'install'
        $dataRoot = Join-Path $caseRoot 'data'
        $payloadRoot = Join-Path $caseRoot 'payload'
        $expectedSchemaRoot = Join-Path $caseRoot 'expected-schema'
        New-Item -ItemType Directory -Path $updaterRoot, (Join-Path $gameRoot 'bin64'), $installRoot, $dataRoot, $payloadRoot, $expectedSchemaRoot -Force | Out-Null

        New-TestProviderPe -Path (Join-Path $gameRoot 'Gw2-64.exe') -Exports @('dummy')
        $componentPaths = @{
            arcDPS = (Join-Path $caseRoot 'downloaded-arcdps.dll')
            bridge = (Join-Path $gameRoot 'arcdps_bridge.dll')
            healing = (Join-Path $gameRoot 'bin64\healing.dll')
            boon = (Join-Path $gameRoot 'bin64\boon.dll')
            extras = (Join-Path $gameRoot 'bin64\extras.dll')
            citadelClient = (Join-Path $installRoot 'GW2Citadel.dll')
            recognitionData = (Join-Path $dataRoot 'marker-cache\recognition\approved.bin')
            cacheSchema = (Join-Path $dataRoot 'marker-cache\cache-schema.json')
        }
        foreach ($name in @('arcDPS', 'bridge', 'healing', 'boon', 'extras')) {
            New-TestProviderPe -Path $componentPaths[$name] -Exports @($script:ProviderBinaryPolicies[$name].RequiredExports)
        }
        Set-Content -LiteralPath $componentPaths.citadelClient -Value 'old client'
        Repair-GW2CitadelCacheSchema -DataRoot $dataRoot -ExpectedVersion 6 -DisposableRelativePaths @('marker-cache\recognition') | Out-Null
        Set-Content -LiteralPath $componentPaths.recognitionData -Value 'approved recognition data'

        $newClient = Join-Path $payloadRoot 'GW2Citadel.dll'
        Set-Content -LiteralPath $newClient -Value 'new package client'
        Repair-GW2CitadelCacheSchema -DataRoot $expectedSchemaRoot -ExpectedVersion 7 -DisposableRelativePaths @() | Out-Null
        $expectedSchema = Join-Path $expectedSchemaRoot 'marker-cache\cache-schema.json'
        $files = @([ordered]@{ path = 'GW2Citadel.dll'; sha256 = (Get-FileHash -LiteralPath $newClient -Algorithm SHA256).Hash })
        [ordered]@{
            schemaVersion = 1
            files = $files
            cacheSchema = [ordered]@{ version = 7; disposablePaths = @('marker-cache\recognition') }
        } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $payloadRoot 'preview-files.sha256.json') -Encoding UTF8
        $archive = Join-Path $caseRoot 'two-phase.zip'
        Compress-Archive -Path (Join-Path $payloadRoot '*') -DestinationPath $archive

        $definitions = @(
            [pscustomobject]@{ name = 'arcDPS'; scope = 'game'; relativePath = 'd3d11.dll' },
            [pscustomobject]@{ name = 'bridge'; scope = 'game'; relativePath = 'arcdps_bridge.dll' },
            [pscustomobject]@{ name = 'healing'; scope = 'game'; relativePath = 'bin64\healing.dll' },
            [pscustomobject]@{ name = 'boon'; scope = 'game'; relativePath = 'bin64\boon.dll' },
            [pscustomobject]@{ name = 'extras'; scope = 'game'; relativePath = 'bin64\extras.dll' },
            [pscustomobject]@{ name = 'citadelClient'; scope = 'install'; relativePath = 'GW2Citadel.dll' },
            [pscustomobject]@{ name = 'recognitionData'; scope = 'data'; relativePath = 'marker-cache\recognition\approved.bin' },
            [pscustomobject]@{ name = 'cacheSchema'; scope = 'data'; relativePath = 'marker-cache\cache-schema.json' }
        )
        $preComponents = @()
        $postComponents = @()
        foreach ($definition in $definitions) {
            $prePath = $componentPaths[$definition.name]
            $postPath = switch ($definition.name) {
                'citadelClient' { $newClient }
                'cacheSchema' { $expectedSchema }
                default { $prePath }
            }
            $preComponents += [pscustomobject]@{ name = $definition.name; scope = $definition.scope; relativePath = $definition.relativePath; sha256 = (Get-FileHash -LiteralPath $prePath -Algorithm SHA256).Hash }
            $postComponents += [pscustomobject]@{ name = $definition.name; scope = $definition.scope; relativePath = $definition.relativePath; sha256 = (Get-FileHash -LiteralPath $postPath -Algorithm SHA256).Hash }
        }
        $preSet = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $preComponents }
        $postSet = [pscustomobject]@{ gameBuild = '1.2.3.4'; components = $postComponents }
        $manifest = [pscustomobject]@{
            release = [pscustomobject]@{
                version = '0.2.0-preview.6'
                downloadUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/two-phase.zip'
                artifacts = @([pscustomobject]@{ name = 'two-phase.zip'; sha256 = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash })
            }
            compatibilitySets = @($preSet, $postSet)
        }
        Mock Get-GW2CitadelVerifiedManifest { $manifest }
        Mock Save-GW2CitadelVerifiedManifestSnapshot {
            [pscustomobject]@{ ManifestPath = (Join-Path $updaterRoot 'verified.json'); SignaturePath = (Join-Path $updaterRoot 'verified.json.sig') }
        }

        $first = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -ManifestPath 'test-manifest' -SignaturePath 'test-signature' -PublicKeyPath 'test-key' -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -GamePath $gameRoot -InstallRoot $installRoot -DataRoot $dataRoot -InstalledArcVersion 'old' -InstalledArcMd5 'old' -PackageDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $archive -Destination $destination } -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $componentPaths.arcDPS -Destination $destination }
        $firstPlan = Get-Content -LiteralPath $first.PendingPlanPath -Raw | ConvertFrom-Json
        @($firstPlan.providerEntries).Count | Should Be 0
        $first.ProviderStatus | Should Match 'deferred'

        Mock Assert-GW2CitadelPendingAuthorization { return $null }
        $installed = Install-GW2CitadelPendingUpdate -PendingPlanPath $first.PendingPlanPath -CurrentVersion '0.2.0-preview.5' -InstallRoot $installRoot -DataRoot $dataRoot -RunningProcessNames @() -ProcessIdentityAction { @() }
        $installed.Status | Should Be 'Installed'
        (Get-FileHash -LiteralPath $componentPaths.cacheSchema -Algorithm SHA256).Hash | Should Be (Get-FileHash -LiteralPath $expectedSchema -Algorithm SHA256).Hash
        (Test-Path -LiteralPath $componentPaths.recognitionData -PathType Leaf) | Should Be $false

        $second = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.6' -ManifestPath 'test-manifest' -SignaturePath 'test-signature' -PublicKeyPath 'test-key' -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -GamePath $gameRoot -InstallRoot $installRoot -DataRoot $dataRoot -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $componentPaths.arcDPS -Destination $destination }
        $secondPlan = Get-Content -LiteralPath $second.PendingPlanPath -Raw | ConvertFrom-Json

        $second.PackageStatus | Should Be 'Current'
        $second.ProviderStatus | Should Be 'Verified for staging'
        @($secondPlan.providerEntries).Count | Should Be 8
        $secondPlan.compatibilitySetId | Should Be (Get-GW2CitadelCompatibilitySetId -Set $postSet)
        $secondPlan.packagePath | Should BeNullOrEmpty
        (Get-Content -LiteralPath (Join-Path $updaterRoot 'arc-observation-state.json') -Raw | ConvertFrom-Json).status | Should Be 'Staged'
    }

    It 'persists a package-first plan instead of an uninstallable combined cache-schema transaction' {
        $updaterRoot = Join-Path $TestDrive ('package-first-' + [guid]::NewGuid().ToString('N'))
        $arc = Join-Path $TestDrive 'package-first-arcdps.dll'
        Set-Content -LiteralPath $arc -Value 'package-first arcDPS'
        $arcHash = (Get-FileHash -LiteralPath $arc -Algorithm SHA256).Hash
        $set = New-CompleteCompatibilitySet -ArcHash $arcHash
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
        $setId = Get-GW2CitadelCompatibilitySetId -Set $set
        $manifest = [pscustomobject]@{
            release = [pscustomobject]@{ version = '0.2.0-preview.6' }
            compatibilitySets = @($set)
        }
        $providerEntries = @($set.components | ForEach-Object {
            [pscustomobject]@{ name = $_.name; stagedName = ($_.name + '.bin'); sha256 = $_.sha256 }
        })
        Mock Get-GW2CitadelVerifiedManifest { $manifest }
        Mock Stage-GW2CitadelPackage {
            [pscustomobject]@{ Status = 'Staged'; Version = '0.2.0-preview.6'; PackagePath = (Join-Path $updaterRoot 'staged.zip'); Sha256 = ('9' * 64) }
        }
        Mock Invoke-GW2CitadelCompatibilityOrchestration {
            [pscustomobject]@{ Status = 'Staged'; SetId = $setId; Path = (Join-Path $updaterRoot 'provider-stage'); Entries = $providerEntries }
        }
        Mock Save-GW2CitadelVerifiedManifestSnapshot {
            [pscustomobject]@{ ManifestPath = (Join-Path $updaterRoot 'verified.json'); SignaturePath = (Join-Path $updaterRoot 'verified.json.sig') }
        }

        $result = Invoke-GW2CitadelProductionUpdateCheck -CurrentVersion '0.2.0-preview.5' -ManifestPath 'test-manifest' -SignaturePath 'test-signature' -PublicKeyPath 'test-key' -UpdaterRoot $updaterRoot -GameBuild '1.2.3.4' -GamePath (Join-Path $TestDrive 'package-first-game') -InstallRoot (Join-Path $TestDrive 'package-first-install') -DataRoot (Join-Path $TestDrive 'package-first-data') -InstalledArcVersion 'old' -InstalledArcMd5 'old' -MetadataAction { [pscustomobject]@{ Version = 'new'; Md5 = 'new' } } -ArcDownloadAction { param($uri, $destination) Copy-Item -LiteralPath $arc -Destination $destination }

        $result.PackageStatus | Should Be 'Staged'
        $result.ProviderStatus | Should Match 'deferred'
        $plan = Get-Content -LiteralPath $result.PendingPlanPath -Raw | ConvertFrom-Json
        @($plan.providerEntries).Count | Should Be 0
        $plan.packagePath | Should Be (Join-Path $updaterRoot 'staged.zip')
        (Get-Content -LiteralPath (Join-Path $updaterRoot 'arc-observation-state.json') -Raw | ConvertFrom-Json).status | Should Be 'Compatibility Pending'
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

    It 'writes identical canonical cache-schema bytes without a per-install timestamp' {
        $firstRoot = Join-Path $TestDrive ('canonical-schema-a-' + [guid]::NewGuid().ToString('N'))
        $secondRoot = Join-Path $TestDrive ('canonical-schema-b-' + [guid]::NewGuid().ToString('N'))
        Repair-GW2CitadelCacheSchema -DataRoot $firstRoot -ExpectedVersion 7 -DisposableRelativePaths @() | Out-Null
        Start-Sleep -Milliseconds 20
        Repair-GW2CitadelCacheSchema -DataRoot $secondRoot -ExpectedVersion 7 -DisposableRelativePaths @() | Out-Null
        $firstSchema = Join-Path $firstRoot 'marker-cache\cache-schema.json'
        $secondSchema = Join-Path $secondRoot 'marker-cache\cache-schema.json'

        (Get-FileHash -LiteralPath $firstSchema -Algorithm SHA256).Hash | Should Be (Get-FileHash -LiteralPath $secondSchema -Algorithm SHA256).Hash
        $parsed = Get-Content -LiteralPath $firstSchema -Raw | ConvertFrom-Json
        $parsed.schemaVersion | Should Be 7
        @($parsed.PSObject.Properties.Name -contains 'rebuiltUtc') | Should Be $false

        $legacyRoot = Join-Path $TestDrive ('canonical-schema-legacy-' + [guid]::NewGuid().ToString('N'))
        $legacyRecognition = Join-Path $legacyRoot 'marker-cache\recognition\keep.bin'
        New-Item -ItemType Directory -Path (Split-Path -Parent $legacyRecognition) -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $legacyRoot 'marker-cache\cache-schema.json') -Value '{"schemaVersion":7,"rebuiltUtc":"legacy"}'
        Set-Content -LiteralPath $legacyRecognition -Value 'keep signed data'
        Repair-GW2CitadelCacheSchema -DataRoot $legacyRoot -ExpectedVersion 7 -DisposableRelativePaths @('marker-cache\recognition') | Out-Null

        (Get-FileHash -LiteralPath (Join-Path $legacyRoot 'marker-cache\cache-schema.json') -Algorithm SHA256).Hash | Should Be (Get-FileHash -LiteralPath $firstSchema -Algorithm SHA256).Hash
        (Get-Content -LiteralPath $legacyRecognition -Raw).Trim() | Should Be 'keep signed data'
    }

    It 'clears disposable caches when the cache schema version is a Boolean' {
        $dataRoot = Join-Path $TestDrive ('boolean-schema-' + [guid]::NewGuid().ToString('N'))
        $recognition = Join-Path $dataRoot 'marker-cache\recognition'
        New-Item -ItemType Directory -Path $recognition -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Value '{"schemaVersion":true}'
        Set-Content -LiteralPath (Join-Path $recognition 'stale.bin') -Value 'stale cache'

        Repair-GW2CitadelCacheSchema -DataRoot $dataRoot -ExpectedVersion 7 -DisposableRelativePaths @('marker-cache\recognition') | Out-Null

        (Test-Path -LiteralPath (Join-Path $recognition 'stale.bin')) | Should Be $false
        ((Get-Content -LiteralPath (Join-Path $dataRoot 'marker-cache\cache-schema.json') -Raw | ConvertFrom-Json).schemaVersion) | Should Be 7
    }
}

Describe 'Patcher 2 owned-extension compatibility file gate' {
    BeforeEach {
        $script:gateCaseRoot = Join-Path $TestDrive ('owned-extension-gate-' + [guid]::NewGuid().ToString('N'))
        $script:gateGameRoot = Join-Path $script:gateCaseRoot 'game'
        $script:gateInstallRoot = Join-Path $script:gateCaseRoot 'install'
        $script:gateUpdaterRoot = Join-Path $script:gateCaseRoot 'updater'
        New-Item -ItemType Directory -Path $script:gateGameRoot, $script:gateInstallRoot, $script:gateUpdaterRoot -Force | Out-Null
        New-TestProviderPe -Path (Join-Path $script:gateGameRoot 'Gw2-64.exe') -Exports @('dummy')
        New-TestProviderPe -Path (Join-Path $script:gateInstallRoot 'GW2Citadel.exe') -Exports @('dummy')
        Set-Content -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -Value 'owned extension bytes'
        $script:gateExtensionHash = (Get-FileHash -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash
    }

    It 'journals an unknown-build disable without mutating while any relevant process is active' {
        $journalPath = Set-GW2CitadelOwnedExtensionGateIntent -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -DesiredState Disabled -ExpectedSha256 $script:gateExtensionHash

        (Test-Path -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -PathType Leaf) | Should Be $true
        { Invoke-GW2CitadelOwnedExtensionGate -JournalPath $journalPath -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -RunningProcessNames @('Gw2-64') } | Should Throw
        (Test-Path -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -PathType Leaf) | Should Be $true
        (Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json).status | Should Be 'Prepared'
    }

    It 'disables and later re-enables the exact owned extension through a recoverable journal' {
        $journalPath = Set-GW2CitadelOwnedExtensionGateIntent -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -DesiredState Disabled -ExpectedSha256 $script:gateExtensionHash

        { Invoke-GW2CitadelOwnedExtensionGate -JournalPath $journalPath -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -RunningProcessNames @() -AfterAtomicMoveAction { throw 'simulated interruption after rename' } } | Should Throw
        (Test-Path -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -PathType Leaf) | Should Be $false

        $recovered = Invoke-GW2CitadelOwnedExtensionGate -JournalPath $journalPath -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -RunningProcessNames @()
        $recovered.Status | Should Be 'Committed'
        (Get-FileHash -LiteralPath $recovered.DisabledPath -Algorithm SHA256).Hash | Should Be $script:gateExtensionHash

        $enableJournal = Set-GW2CitadelOwnedExtensionGateIntent -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -DesiredState Enabled -ExpectedSha256 $script:gateExtensionHash
        $enabled = Invoke-GW2CitadelOwnedExtensionGate -JournalPath $enableJournal -GamePath $script:gateGameRoot -InstallRoot $script:gateInstallRoot -UpdaterRoot $script:gateUpdaterRoot -RunningProcessNames @()

        $enabled.Status | Should Be 'Committed'
        (Get-FileHash -LiteralPath (Join-Path $script:gateGameRoot 'arcdps_gw2citadel.dll') -Algorithm SHA256).Hash | Should Be $script:gateExtensionHash
        (Test-Path -LiteralPath $enabled.DisabledPath) | Should Be $false
    }

    It 'keeps the optional legacy healing provider and configuration outside the exact superseded allowlist' {
        ($script:GW2CitadelSupersededProviders -ccontains 'arcdps_healing_stats.dll') | Should Be $false
        ($script:GW2CitadelSupersededProviderConfigurations -ccontains 'arcdps_healing_stats.ini') | Should Be $false
    }
}

