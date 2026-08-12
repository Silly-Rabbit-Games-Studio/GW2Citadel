[CmdletBinding()]
param(
    [string]$Version,
    [string]$OutputRoot,
    [switch]$VerifyExtracted
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repoRoot 'src\GW2Citadel\GW2Citadel.csproj'
$nativeBuildScript = Join-Path $repoRoot 'scripts\Build-ArcExtension.ps1'
$publicKeySource = Join-Path $repoRoot 'trust\visible-marker-preview-signing-public.cer'
$publicKeySha256 = '54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638'
$signingKeyName = 'GW2Citadel-VisibleMarker-Preview-P256'
$usingDefaultOutput = [string]::IsNullOrWhiteSpace($OutputRoot)

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $Version = [string]($project.Project.PropertyGroup.Version | Select-Object -First 1)
}
if ([string]::IsNullOrWhiteSpace($Version) -or
    $Version -cnotmatch '^\d+\.\d+\.\d+(?:-preview\.\d+)?$') {
    throw "Unsupported version token '$Version'. Expected MAJOR.MINOR.PATCH or MAJOR.MINOR.PATCH-preview.NUMBER."
}

if ($usingDefaultOutput) {
    $OutputRoot = Join-Path $repoRoot 'artifacts\patcher2-preview'
    $manifestDirectory = Join-Path $repoRoot 'artifacts\manifests'
}
else {
    $OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
    $manifestDirectory = Join-Path $OutputRoot 'manifests'
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$publishRoot = Join-Path $OutputRoot 'build\publish'
$packageName = "GW2Citadel-Patcher2-v$Version-win-x64"
$packageRoot = Join-Path $OutputRoot "staging\$packageName"
$zipPath = Join-Path $OutputRoot "$packageName.zip"
$manifestPath = Join-Path $manifestDirectory 'GW2Citadel-patcher2-preview.json'
$signaturePath = "$manifestPath.sig"

$ownedFiles = @(
    'GW2Citadel.exe',
    'GW2Citadel.dll',
    'GW2Citadel.Protocol.dll',
    'GW2Citadel.deps.json',
    'GW2Citadel.runtimeconfig.json',
    'arcdps_gw2citadel.dll',
    'GW2Citadel-Self-Repair.ps1',
    'trust\patcher2-signing-public.cer'
)
$runtimeFiles = @(
    'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll'
)
$documentationFiles = @(
    'README.md',
    'SECURITY.txt',
    'THIRD_PARTY_NOTICES.md',
    'RELEASE_NOTES.txt',
    'LICENSE',
    'docs\testing\patcher2-owned-extension-checklist.md'
)
$packageAllowlist = @($ownedFiles + $runtimeFiles + $documentationFiles + 'SHA256.txt')
$borrowedProviderDlls = @(
    'd3d11.dll',
    'arcdps_bridge.dll',
    'arcdps_healing_stats.dll',
    'd3d9_arcdps_table.dll',
    'arcdps_unofficial_extras.dll'
)

function Assert-PathInsideRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Root
    )

    $fullPath = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $fullRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    if ($fullPath -ieq $fullRoot -or
        -not $fullPath.StartsWith($fullRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the exact preview output root: $fullPath"
    }
    $cursor = $fullPath
    while (-not [string]::IsNullOrWhiteSpace($cursor)) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to clean through a reparse point: $cursor"
            }
        }
        if ($cursor -ieq $fullRoot) { break }
        $parent = Split-Path -Parent $cursor
        if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $cursor) {
            throw "Unable to validate preview output ancestry: $fullPath"
        }
        $cursor = $parent
    }
    return $fullPath
}

function Reset-PreviewDirectory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $safePath = Assert-PathInsideRoot -Path $Path -Root $OutputRoot
    if (Test-Path -LiteralPath $safePath) {
        Remove-Item -LiteralPath $safePath -Recurse -Force
    }
    New-Item -ItemType Directory -Path $safePath -Force | Out-Null
}

function Assert-Amd64PortableExecutable {
    param([Parameter(Mandatory = $true)][string]$Path)

    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 64 -or $bytes[0] -ne 0x4d -or $bytes[1] -ne 0x5a) {
        throw "Packaged binary is not a portable executable: $Path"
    }
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
    if ($peOffset -lt 0 -or $peOffset + 6 -gt $bytes.Length -or
        $bytes[$peOffset] -ne 0x50 -or $bytes[$peOffset + 1] -ne 0x45) {
        throw "Packaged binary has an invalid PE header: $Path"
    }
    $machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
    if ($machine -ne 0x8664) { throw "Packaged binary is not AMD64: $Path" }
}

function Copy-AllowlistedFile {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$RelativeDestination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
        throw "Allowlisted package source is missing: $Source"
    }
    $destination = Join-Path $packageRoot $RelativeDestination
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $destination
}

function Get-PackageRelativeFiles {
    param([Parameter(Mandatory = $true)][string]$Root)

    @(Get-ChildItem -LiteralPath $Root -Recurse -File | ForEach-Object {
        $_.FullName.Substring($Root.Length + 1).Replace('\', '/')
    } | Sort-Object)
}

function Assert-PackageAllowlist {
    param([Parameter(Mandatory = $true)][string]$Root)

    $actual = @(Get-PackageRelativeFiles -Root $Root)
    $expected = @($packageAllowlist | ForEach-Object { $_.Replace('\', '/') } | Sort-Object)
    $difference = @(Compare-Object -ReferenceObject $expected -DifferenceObject $actual)
    if ($difference.Count -ne 0) {
        throw "Package content differs from the explicit allowlist: $($difference | Out-String)"
    }
    $borrowed = @(Get-ChildItem -LiteralPath $Root -Recurse -File | Where-Object {
        $borrowedProviderDlls -icontains $_.Name
    })
    if ($borrowed.Count -ne 0) {
        throw "Borrowed provider binary entered the package: $($borrowed.FullName -join ', ')"
    }
}

function Write-Sha256Inventory {
    param([Parameter(Mandatory = $true)][string]$Root)

    $lines = foreach ($file in Get-ChildItem -LiteralPath $Root -Recurse -File |
        Where-Object Name -cne 'SHA256.txt' | Sort-Object FullName) {
        $relative = $file.FullName.Substring($Root.Length + 1).Replace('\', '/')
        '{0}  {1}' -f (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash, $relative
    }
    Set-Content -LiteralPath (Join-Path $Root 'SHA256.txt') -Value $lines -Encoding ASCII
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory = $true)][string]$SourceRoot,
        [Parameter(Mandatory = $true)][string]$DestinationPath
    )

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $DestinationPath) {
        $safeZip = Assert-PathInsideRoot -Path $DestinationPath -Root $OutputRoot
        Remove-Item -LiteralPath $safeZip -Force
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent $DestinationPath) -Force | Out-Null
    $stream = [IO.File]::Open($DestinationPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($file in Get-ChildItem -LiteralPath $SourceRoot -Recurse -File | Sort-Object FullName) {
                $relative = $file.FullName.Substring($SourceRoot.Length + 1).Replace('\', '/')
                $entry = $archive.CreateEntry($relative, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = [datetimeoffset]::new(2000, 1, 1, 0, 0, 0, [timespan]::Zero)
                $input = [IO.File]::OpenRead($file.FullName)
                try {
                    $output = $entry.Open()
                    try { $input.CopyTo($output) }
                    finally { $output.Dispose() }
                }
                finally { $input.Dispose() }
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Write-SignedOwnedManifest {
    param(
        [Parameter(Mandatory = $true)][string]$ClientPath,
        [Parameter(Mandatory = $true)][string]$ExtensionPath
    )

    New-Item -ItemType Directory -Path $manifestDirectory -Force | Out-Null
    $fixtureVersion = "$Version-patcher2-fixture"
    $manifest = [ordered]@{
        manifestVersion = 2
        signature = [ordered]@{
            algorithm = 'ECDSA_P256_SHA256'
            publicKeySha256 = $publicKeySha256
            detachedSignature = 'GW2Citadel-patcher2-preview.json.sig'
        }
        repositoryOrigin = 'https://github.com/gameforgecollective/GW2Citadel'
        channel = 'patcher2-preview'
        version = $fixtureVersion
        published = $false
        dataClassification = 'non-production local-build preview fixture'
        compatibilityData = 'non-production synthetic GW2 build 170001 fixture; not live release evidence'
        ownedAssets = @(
            [ordered]@{
                name = 'GW2Citadel.exe'
                downloadUrl = "https://github.com/gameforgecollective/GW2Citadel/releases/download/v$fixtureVersion/GW2Citadel.exe"
                sha256 = (Get-FileHash -LiteralPath $ClientPath -Algorithm SHA256).Hash
                size = (Get-Item -LiteralPath $ClientPath).Length
                target = 'install\GW2Citadel.exe'
                compatibleGw2Build = [ordered]@{ minimum = 170001; maximum = 170001 }
            },
            [ordered]@{
                name = 'arcdps_gw2citadel.dll'
                downloadUrl = "https://github.com/gameforgecollective/GW2Citadel/releases/download/v$fixtureVersion/arcdps_gw2citadel.dll"
                sha256 = (Get-FileHash -LiteralPath $ExtensionPath -Algorithm SHA256).Hash
                size = (Get-Item -LiteralPath $ExtensionPath).Length
                target = 'game\arcdps_gw2citadel.dll'
                compatibleGw2Build = [ordered]@{ minimum = 170001; maximum = 170001 }
            }
        )
        officialProvider = [ordered]@{
            name = 'd3d11.dll'
            displayName = 'Official arcDPS'
            ownedByGW2Citadel = $false
            downloadUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll'
            requiresUserConfirmation = $true
        }
        optionalLegacyProviders = @(
            [ordered]@{
                name = 'arcdps_healing_stats.dll'
                required = $false
                ownedByGW2Citadel = $false
                migrationAction = 'preserve'
                liveReception = 'not provided by owned extension'
            }
        )
    }
    $manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

    $provider = [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
    $key = [Security.Cryptography.CngKey]::Open($signingKeyName, $provider)
    try {
        $signer = New-Object Security.Cryptography.ECDsaCng($key)
        try {
            $signature = $signer.SignData([IO.File]::ReadAllBytes($manifestPath), [Security.Cryptography.HashAlgorithmName]::SHA256)
            [IO.File]::WriteAllBytes($signaturePath, $signature)
        }
        finally { $signer.Dispose() }
    }
    finally { $key.Dispose() }
}

function Assert-SignedOwnedManifest {
    param([Parameter(Mandatory = $true)][string]$PackagedPublicKeyPath)

    # The helper has top-level parameters named ManifestPath, SignaturePath,
    # and PublicKeyPath. Preserve the builder values before importing it into
    # this function scope.
    $ownedManifestPath = $manifestPath
    $ownedSignaturePath = $signaturePath
    $ownedPublicKeyPath = $PackagedPublicKeyPath
    $repairScript = Join-Path $packageRoot 'GW2Citadel-Self-Repair.ps1'
    . $repairScript -LibraryMode
    $verified = Get-GW2CitadelVerifiedPatcher2Manifest -ManifestPath $ownedManifestPath -SignaturePath $ownedSignaturePath -PublicKeyPath $ownedPublicKeyPath
    if ($verified.published -ne $false -or
        -not ([string]$verified.compatibilityData).Contains('synthetic')) {
        throw 'The local Patcher 2 fixture must remain unpublished and synthetic.'
    }
}

function Invoke-ExtractedSmoke {
    $smokeRoot = Join-Path ([IO.Path]::GetTempPath()) ('GW2Citadel-Patcher2-Smoke-' + [guid]::NewGuid().ToString('N'))
    $localData = Join-Path $smokeRoot 'local-app-data'
    $extractRoot = Join-Path $smokeRoot 'extracted'
    $process = $null
    try {
        New-Item -ItemType Directory -Path $localData, $extractRoot -Force | Out-Null
        Expand-Archive -LiteralPath $zipPath -DestinationPath $extractRoot
        Assert-PackageAllowlist -Root $extractRoot

        $startInfo = New-Object Diagnostics.ProcessStartInfo
        $startInfo.FileName = Join-Path $extractRoot 'GW2Citadel.exe'
        $startInfo.Arguments = '--package-smoke-test'
        $startInfo.WorkingDirectory = $extractRoot
        $startInfo.UseShellExecute = $false
        $startInfo.EnvironmentVariables['LOCALAPPDATA'] = $localData
        $startInfo.EnvironmentVariables['APPDATA'] = (Join-Path $smokeRoot 'roaming-app-data')
        $process = [Diagnostics.Process]::Start($startInfo)
        if ($null -eq $process) { throw 'Extracted startup returned no process.' }
        try { $process.WaitForInputIdle(10000) | Out-Null } catch { }

        $deadline = [datetime]::UtcNow.AddSeconds(20)
        while (-not $process.HasExited -and $process.MainWindowHandle -eq [intptr]::Zero -and [datetime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 100
            $process.Refresh()
        }
        if ($process.HasExited) { throw "Extracted startup exited early with code $($process.ExitCode)." }
        if ($process.MainWindowHandle -eq [intptr]::Zero) { throw 'Extracted startup did not present a closable main window.' }
        # WPF creates the native main handle before the async Loaded handler has
        # finished creating the companion panels. Let that real startup path
        # settle so the normal close handler can close every owned window.
        Start-Sleep -Milliseconds 1500
        $process.Refresh()
        if ($process.HasExited) { throw "Extracted startup exited during initialization with code $($process.ExitCode)." }
        if (-not $process.CloseMainWindow()) { throw 'Normal-close request was not accepted by the extracted main window.' }
        if (-not $process.WaitForExit(20000)) { throw 'Extracted application did not finish normal close within 20 seconds.' }
        if ($process.ExitCode -ne 0) { throw "Extracted normal close returned exit code $($process.ExitCode)." }
        return [pscustomobject]@{ StartupStatus = 'PASS'; NormalCloseExitCode = 0 }
    }
    finally {
        if ($null -ne $process -and -not $process.HasExited) {
            try { $process.Kill() } catch { }
            try { $process.WaitForExit(5000) | Out-Null } catch { }
        }
        if ($null -ne $process) { $process.Dispose() }
        if (Test-Path -LiteralPath $smokeRoot) { Remove-Item -LiteralPath $smokeRoot -Recurse -Force }
    }
}

if (-not (Test-Path -LiteralPath $publicKeySource -PathType Leaf) -or
    (Get-FileHash -LiteralPath $publicKeySource -Algorithm SHA256).Hash -cne $publicKeySha256) {
    throw 'The pinned preview public certificate is missing or changed.'
}
$cngProvider = [Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
if (-not [Security.Cryptography.CngKey]::Exists($signingKeyName, $cngProvider)) {
    throw 'BLOCKED: the non-exportable preview signing key is unavailable in the Windows user key store.'
}

New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
Reset-PreviewDirectory -Path $publishRoot
Reset-PreviewDirectory -Path $packageRoot

& $nativeBuildScript -Configuration Release
if ($LASTEXITCODE -ne 0) { throw "Native Release build failed with exit code $LASTEXITCODE." }
$nativeDll = 'C:\.gw2citadel-build\arc-extension\Release\arcdps_gw2citadel.dll'
Assert-Amd64PortableExecutable -Path $nativeDll

& dotnet publish $projectPath -c Release -r win-x64 --self-contained false -o $publishRoot --nologo "/p:Version=$Version" "/p:InformationalVersion=$Version"
if ($LASTEXITCODE -ne 0) { throw "Managed x64 Release publish failed with exit code $LASTEXITCODE." }
Assert-Amd64PortableExecutable -Path (Join-Path $publishRoot 'GW2Citadel.exe')

foreach ($name in @('GW2Citadel.exe', 'GW2Citadel.dll', 'GW2Citadel.Protocol.dll', 'GW2Citadel.deps.json', 'GW2Citadel.runtimeconfig.json')) {
    Copy-AllowlistedFile -Source (Join-Path $publishRoot $name) -RelativeDestination $name
}
foreach ($name in $runtimeFiles) {
    Copy-AllowlistedFile -Source (Join-Path $publishRoot $name) -RelativeDestination $name
}
Copy-AllowlistedFile -Source $nativeDll -RelativeDestination 'arcdps_gw2citadel.dll'
Copy-AllowlistedFile -Source (Join-Path $repoRoot 'GW2Citadel-Self-Repair.ps1') -RelativeDestination 'GW2Citadel-Self-Repair.ps1'
Copy-AllowlistedFile -Source $publicKeySource -RelativeDestination 'trust\patcher2-signing-public.cer'
foreach ($name in $documentationFiles) {
    Copy-AllowlistedFile -Source (Join-Path $repoRoot $name) -RelativeDestination $name
}

Write-Sha256Inventory -Root $packageRoot
Assert-PackageAllowlist -Root $packageRoot
Assert-Amd64PortableExecutable -Path (Join-Path $packageRoot 'GW2Citadel.exe')
Assert-Amd64PortableExecutable -Path (Join-Path $packageRoot 'arcdps_gw2citadel.dll')
Write-SignedOwnedManifest -ClientPath (Join-Path $packageRoot 'GW2Citadel.exe') -ExtensionPath (Join-Path $packageRoot 'arcdps_gw2citadel.dll')
Assert-SignedOwnedManifest -PackagedPublicKeyPath (Join-Path $packageRoot 'trust\patcher2-signing-public.cer')
New-DeterministicZip -SourceRoot $packageRoot -DestinationPath $zipPath

$smoke = $null
if ($VerifyExtracted) { $smoke = Invoke-ExtractedSmoke }

[pscustomobject]@{
    Version = $Version
    ZipPath = $zipPath
    Sha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    ManifestPath = $manifestPath
    SignaturePath = $signaturePath
    PackageRoot = $packageRoot
    StartupStatus = if ($null -eq $smoke) { 'NOT TESTED' } else { $smoke.StartupStatus }
    NormalCloseExitCode = if ($null -eq $smoke) { $null } else { $smoke.NormalCloseExitCode }
}
