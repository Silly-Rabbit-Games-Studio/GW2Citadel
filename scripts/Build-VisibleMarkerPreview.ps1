[CmdletBinding()]
param(
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repoRoot 'src\GW2Citadel\GW2Citadel.csproj'
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $Version = [string]($project.Project.PropertyGroup.Version | Select-Object -First 1)
}
if ([string]::IsNullOrWhiteSpace($Version)) { throw 'The authoritative project version is missing.' }
if ($Version -cnotmatch '^\d+\.\d+\.\d+(?:\.\d+)?(?:-preview\.\d+)?$') {
    throw "Unsupported version token '$Version'. Expected three or four numeric parts, optionally followed by -preview.NUMBER."
}
$artifactRoot = Join-Path $repoRoot 'artifacts'
$previewRoot = Join-Path $artifactRoot 'preview'
$publishParent = Join-Path $artifactRoot 'publish'
$publishRoot = Join-Path $publishParent $Version
$packageRoot = Join-Path $previewRoot "GW2Citadel-Visible-Marker-Mirror-v$Version"
$zipName = "GW2Citadel-Visible-Marker-Mirror-v$Version-win-x64.zip"
$zipPath = Join-Path $previewRoot $zipName
$manifestDirectory = Join-Path $artifactRoot 'manifests'
$manifestPath = Join-Path $manifestDirectory 'GW2Citadel-visible-marker-preview.json'
$signaturePath = "$manifestPath.sig"
$publicKeyPath = Join-Path $repoRoot 'trust\visible-marker-preview-signing-public.cer'
$publicKeySha256 = '54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638'
$signingKeyName = 'GW2Citadel-VisibleMarker-Preview-P256'

function Assert-PreviewCleanupPath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$ExpectedParent,
        [Parameter(Mandatory = $true)][string]$ExpectedLeaf
    )

    $resolved = [IO.Path]::GetFullPath($Path)
    $expectedParentPath = [IO.Path]::GetFullPath($ExpectedParent).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolved).TrimEnd('\') -ine $expectedParentPath -or
        [IO.Path]::GetFileName($resolved) -cne $ExpectedLeaf) {
        throw "Refusing to clean a path outside its exact artifact subroot: $resolved"
    }

    $boundary = [IO.Path]::GetFullPath($repoRoot).TrimEnd('\')
    $cursor = $resolved
    while (-not [string]::IsNullOrWhiteSpace($cursor)) {
        $normalizedCursor = [IO.Path]::GetFullPath($cursor).TrimEnd('\')
        if ($normalizedCursor -ine $boundary -and
            -not $normalizedCursor.StartsWith($boundary + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to clean a path whose filesystem ancestry escaped the repository: $resolved"
        }
        if (Test-Path -LiteralPath $normalizedCursor) {
            $item = Get-Item -LiteralPath $normalizedCursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing recursive artifact cleanup through a reparse point: $normalizedCursor"
            }
        }
        if ($normalizedCursor -ieq $boundary) { break }
        $parent = Split-Path -Parent $normalizedCursor
        if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $normalizedCursor) {
            throw "Refusing to clean a path with unverifiable filesystem ancestry: $resolved"
        }
        $cursor = $parent
    }
    return $resolved
}

function Assert-PreviewBinaryVersion {
    param(
        [Parameter(Mandatory = $true)][string]$RepairScriptPath,
        [Parameter(Mandatory = $true)][string]$AssemblyPath,
        [Parameter(Mandatory = $true)][string]$ExpectedVersion
    )

    # The repair script has top-level parameters named ManifestPath,
    # SignaturePath, and PublicKeyPath. Import it inside this function scope so
    # those parameters cannot overwrite the package builder's path variables.
    . $RepairScriptPath -LibraryMode
    Assert-GW2CitadelBinaryInformationalVersion -AssemblyPath $AssemblyPath -ExpectedVersion $ExpectedVersion | Out-Null
}

$cleanupTargets = @(
    [pscustomobject]@{ Path = $publishRoot; Parent = $publishParent; Leaf = $Version },
    [pscustomobject]@{ Path = $packageRoot; Parent = $previewRoot; Leaf = "GW2Citadel-Visible-Marker-Mirror-v$Version" }
)
foreach ($target in $cleanupTargets) {
    $resolved = Assert-PreviewCleanupPath -Path ([string]$target.Path) -ExpectedParent ([string]$target.Parent) -ExpectedLeaf ([string]$target.Leaf)
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
$resolvedZipPath = Assert-PreviewCleanupPath -Path $zipPath -ExpectedParent $previewRoot -ExpectedLeaf $zipName
if (Test-Path -LiteralPath $resolvedZipPath) { Remove-Item -LiteralPath $resolvedZipPath -Force }
if (-not (Test-Path -LiteralPath $publicKeyPath -PathType Leaf) -or (Get-FileHash -LiteralPath $publicKeyPath -Algorithm SHA256).Hash -cne $publicKeySha256) {
    throw 'The pinned preview release public certificate is missing or changed.'
}
if (-not [System.Security.Cryptography.CngKey]::Exists($signingKeyName, [System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)) {
    throw 'BLOCKED: the non-exportable preview release signing key is unavailable in the Windows user key store.'
}

New-Item -ItemType Directory -Path $publishRoot, $packageRoot, $manifestDirectory -Force | Out-Null
& dotnet publish $projectPath -c Release -r win-x64 --self-contained false -o $publishRoot --nologo "/p:Version=$Version" "/p:InformationalVersion=$Version"
if ($LASTEXITCODE -ne 0) { throw "Release publish failed with exit code $LASTEXITCODE." }
$repairScriptPath = Join-Path $repoRoot 'GW2Citadel-Self-Repair.ps1'
Assert-PreviewBinaryVersion -RepairScriptPath $repairScriptPath -AssemblyPath (Join-Path $publishRoot 'GW2Citadel.dll') -ExpectedVersion $Version

$publishFiles = @(
    'GW2Citadel.exe',
    'GW2Citadel.dll',
    'GW2Citadel.Ocr.dll',
    'GW2Citadel.Protocol.dll',
    'GW2Citadel.deps.json',
    'GW2Citadel.runtimeconfig.json',
    'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll'
)
foreach ($name in $publishFiles) {
    $source = Join-Path $publishRoot $name
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Published file is missing: $name" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $packageRoot $name)
}
Assert-PreviewBinaryVersion -RepairScriptPath $repairScriptPath -AssemblyPath (Join-Path $packageRoot 'GW2Citadel.dll') -ExpectedVersion $Version

foreach ($name in @('GW2Citadel-Self-Repair.ps1', 'GW2Citadel-ExitCrash-Fixer.ps1', 'README.md', 'SECURITY.txt', 'LICENSE', 'THIRD_PARTY_NOTICES.md')) {
    Copy-Item -LiteralPath (Join-Path $repoRoot $name) -Destination (Join-Path $packageRoot $name)
}
$packageTrust = Join-Path $packageRoot 'trust'
New-Item -ItemType Directory -Path $packageTrust -Force | Out-Null
Copy-Item -LiteralPath $publicKeyPath -Destination (Join-Path $packageTrust 'visible-marker-preview-signing-public.cer')
Copy-Item -LiteralPath $publicKeyPath -Destination (Join-Path $packageTrust 'patcher2-signing-public.cer')

$patchSource = Join-Path $repoRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix'
$patchDestination = Join-Path $packageRoot 'patches\arcdps-bridge-v1.0.4-shutdown-fix'
New-Item -ItemType Directory -Path $patchDestination -Force | Out-Null
foreach ($file in Get-ChildItem -LiteralPath $patchSource -File) {
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $patchDestination $file.Name)
}

$packageFiles = @()
foreach ($file in Get-ChildItem -LiteralPath $packageRoot -Recurse -File | Sort-Object FullName) {
    $relative = $file.FullName.Substring($packageRoot.Length + 1).Replace('\', '/')
    $packageFiles += [ordered]@{
        path = $relative
        sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
}
$fileManifest = [ordered]@{
    schemaVersion = 1
    version = $Version
    generatedUtc = [datetime]::UtcNow.ToString('o')
    cacheSchema = [ordered]@{
        version = 1
        disposablePaths = @('marker-cache/recognition', 'marker-cache/frames')
    }
    files = $packageFiles
}
$fileManifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $packageRoot 'preview-files.sha256.json') -Encoding UTF8

Compress-Archive -Path (Join-Path $packageRoot '*') -DestinationPath $zipPath -CompressionLevel Optimal
if (-not (Test-Path -LiteralPath $zipPath -PathType Leaf)) { throw 'Preview archive creation produced no ZIP.' }
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash

$manifest = [ordered]@{
    manifestVersion = 1
    signature = [ordered]@{
        algorithm = 'ECDSA_P256_SHA256'
        publicKeySha256 = $publicKeySha256
        detachedSignature = 'GW2Citadel-visible-marker-preview.json.sig'
    }
    repositoryOrigin = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel'
    updateFeedUrl = 'https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/latest/download/GW2Citadel-visible-marker-preview.json'
    installedVersion = $Version
    channel = 'preview'
    published = $false
    schedule = [ordered]@{
        startupCheck = $true
        intervalMinutes = 20
        singleFlight = $true
    }
    release = [ordered]@{
        version = $Version
        downloadUrl = "https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v$Version/$zipName"
        artifacts = @(
            [ordered]@{
                name = $zipName
                kind = 'windows-preview-zip'
                localPath = "artifacts/preview/$zipName"
                sha256 = $zipHash
            }
        )
    }
    providers = [ordered]@{
        arcDps = [ordered]@{
            versionUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.version'
            md5Url = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll.md5sum'
            downloadUrl = 'https://www.deltaconnected.com/arcdps/x64/d3d11.dll'
            compatibilityStatus = 'Compatibility Pending'
        }
        bridge = [ordered]@{
            version = '1.0.4-gw2citadel-shutdown-fix'
            sha256 = 'FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4'
        }
        healing = [ordered]@{ compatibilityStatus = 'Compatibility Pending' }
        boon = [ordered]@{ compatibilityStatus = 'Compatibility Pending' }
        extras = [ordered]@{ compatibilityStatus = 'Compatibility Pending' }
    }
    compatibilitySets = @()
    compatibilityStatus = 'Compatibility Pending - no complete provider, client, recognition, and cache SHA-256 set is approved'
    protectedGamePaths = @('Gw2-64.exe', 'Gw2.exe', 'Gw2.dat', 'ArenaNet.pkg')
    cacheSchema = [ordered]@{
        version = 1
        path = 'marker-cache/cache-schema.json'
        disposablePaths = @('marker-cache/recognition', 'marker-cache/frames')
    }
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
$signingKey = [System.Security.Cryptography.CngKey]::Open($signingKeyName, [System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider)
try {
    $signer = New-Object System.Security.Cryptography.ECDsaCng($signingKey)
    try {
        $signature = $signer.SignData([IO.File]::ReadAllBytes($manifestPath), [System.Security.Cryptography.HashAlgorithmName]::SHA256)
        [IO.File]::WriteAllBytes($signaturePath, $signature)
    }
    finally { $signer.Dispose() }
}
finally { $signingKey.Dispose() }

[pscustomobject]@{
    Version = $Version
    ZipPath = $zipPath
    Sha256 = $zipHash
    ManifestPath = $manifestPath
    SignaturePath = $signaturePath
}
