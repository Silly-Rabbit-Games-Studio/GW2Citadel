$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$builderPath = Join-Path $repoRoot 'scripts\Build-Patcher2Preview.ps1'

if (-not [Security.Cryptography.CngKey]::Exists('GW2Citadel-VisibleMarker-Preview-P256', [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)) {
    Describe 'Patcher 2 preview package' {
        It 'needs the private preview signing key, which only exists on the original build PC' -Skip { }
    }
    return
}

Describe 'Patcher 2 preview package' {
    BeforeAll {
        $script:buildResult = $null
        $script:extractedRoot = Join-Path $TestDrive 'extracted'

        if (Test-Path -LiteralPath $builderPath -PathType Leaf) {
            $outputRoot = Join-Path $TestDrive 'output'
            $script:buildResult = @(& $builderPath -OutputRoot $outputRoot -VerifyExtracted) |
                Where-Object { $null -ne $_.PSObject.Properties['ZipPath'] } |
                Select-Object -Last 1
            Expand-Archive -LiteralPath $script:buildResult.ZipPath -DestinationPath $script:extractedRoot
        }
    }

    It 'provides the Patcher 2 package builder' {
        (Test-Path -LiteralPath $builderPath -PathType Leaf) | Should Be $true
    }

    It 'refuses a reparse-point output root before building or cleaning through it' {
        $outside = Join-Path $TestDrive 'outside-output'
        $linked = Join-Path $TestDrive 'linked-output'
        New-Item -ItemType Directory -Path $outside | Out-Null
        New-Item -ItemType Junction -Path $linked -Target $outside | Out-Null

        { & $builderPath -OutputRoot $linked -Version '0.2.5' } | Should Throw
    }

    It 'starts and normally closes from a clean extraction with exit code zero' {
        $script:buildResult.StartupStatus | Should Be 'PASS'
        $script:buildResult.NormalCloseExitCode | Should Be 0
    }

    It 'contains only the explicit companion, updater, trust, and documentation allowlist' {
        $script:buildResult | Should Not BeNullOrEmpty
        $files = @(Get-ChildItem -LiteralPath $script:extractedRoot -Recurse -File | ForEach-Object {
            $_.FullName.Substring($script:extractedRoot.Length + 1)
        } | Sort-Object)
        $expected = @(
            'docs\testing\patcher2-owned-extension-checklist.md',
            'GW2Citadel.deps.json',
            'GW2Citadel.dll',
            'GW2Citadel.exe',
            'GW2Citadel.Ocr.dll',
            'GW2Citadel.Protocol.dll',
            'GW2Citadel.runtimeconfig.json',
            'GW2Citadel-Self-Repair.ps1',
            'LICENSE',
            'Microsoft.Web.WebView2.Core.dll',
            'Microsoft.Web.WebView2.Wpf.dll',
            'README.md',
            'RELEASE_NOTES.txt',
            'SECURITY.txt',
            'SHA256.txt',
            'THIRD_PARTY_NOTICES.md',
            'trust\patcher2-signing-public.cer',
            'arcdps_gw2citadel.dll'
        ) | Sort-Object

        $files.Count | Should Be $expected.Count
        for ($index = 0; $index -lt $expected.Count; $index++) {
            $files[$index] | Should Be $expected[$index]
        }
    }

    It 'contains the owned extension and no borrowed provider DLLs' {
        $files = @(Get-ChildItem -LiteralPath $script:extractedRoot -Recurse -File | ForEach-Object Name)
        ($files -ccontains 'arcdps_gw2citadel.dll') | Should Be $true
        ($files -ccontains 'd3d11.dll') | Should Be $false
        ($files -ccontains 'arcdps_bridge.dll') | Should Be $false
        ($files -ccontains 'arcdps_healing_stats.dll') | Should Be $false
        ($files -ccontains 'd3d9_arcdps_table.dll') | Should Be $false
        ($files -ccontains 'arcdps_unofficial_extras.dll') | Should Be $false
    }

    It 'publishes a complete SHA-256 inventory for every other packaged file' {
        $inventoryPath = Join-Path $script:extractedRoot 'SHA256.txt'
        $inventory = @{}
        foreach ($line in Get-Content -LiteralPath $inventoryPath) {
            if ($line -notmatch '^([A-F0-9]{64})  (.+)$') { throw "Invalid SHA-256 inventory line: $line" }
            $inventory[$Matches[2]] = $Matches[1]
        }

        $files = @(Get-ChildItem -LiteralPath $script:extractedRoot -Recurse -File |
            Where-Object Name -cne 'SHA256.txt')
        $inventory.Count | Should Be $files.Count
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($script:extractedRoot.Length + 1).Replace('\', '/')
            $inventory.ContainsKey($relative) | Should Be $true
            $inventory[$relative] | Should Be (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }

    It 'signs an unpublished synthetic owned manifest that matches the package binaries' {
        $ownedManifestPath = [string]$script:buildResult.ManifestPath
        $ownedSignaturePath = [string]$script:buildResult.SignaturePath
        $ownedPublicKeyPath = Join-Path $script:extractedRoot 'trust\patcher2-signing-public.cer'
        $repairScript = Join-Path $script:extractedRoot 'GW2Citadel-Self-Repair.ps1'
        . $repairScript -LibraryMode

        $manifest = Get-GW2CitadelVerifiedPatcher2Manifest -ManifestPath $ownedManifestPath -SignaturePath $ownedSignaturePath -PublicKeyPath $ownedPublicKeyPath
        $manifest.published | Should Be $false
        $manifest.dataClassification | Should Match '^non-production'
        $manifest.compatibilityData | Should Match 'synthetic'
        @($manifest.ownedAssets.name) | Should Be @('GW2Citadel.exe', 'arcdps_gw2citadel.dll')
        @($manifest.ownedAssets | Where-Object name -ceq 'd3d11.dll').Count | Should Be 0
        @($manifest.optionalLegacyProviders).Count | Should Be 1
        $manifest.optionalLegacyProviders[0].name | Should Be 'arcdps_healing_stats.dll'
        $manifest.optionalLegacyProviders[0].required | Should Be $false
        $manifest.optionalLegacyProviders[0].ownedByGW2Citadel | Should Be $false
        $manifest.optionalLegacyProviders[0].migrationAction | Should Be 'preserve'
        $manifest.optionalLegacyProviders[0].liveReception | Should Be 'not provided by owned extension'

        foreach ($asset in $manifest.ownedAssets) {
            $packagedPath = Join-Path $script:extractedRoot ([string]$asset.name)
            $asset.sha256 | Should Be (Get-FileHash -LiteralPath $packagedPath -Algorithm SHA256).Hash
            ([long]$asset.size) | Should Be (Get-Item -LiteralPath $packagedPath).Length
        }
    }
}

