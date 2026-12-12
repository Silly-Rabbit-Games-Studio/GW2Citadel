[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$OutputDirectory,

    [string]$ExpectedVersion,

    [string]$NuGetConfig
)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'Build the Windows release on a Windows x64 machine with the .NET SDK and Visual C++ Build Tools.'
}

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repo 'src\GW2Citadel\GW2Citadel.csproj'
$versionNodes = ([xml](Get-Content -LiteralPath $project -Raw)).SelectNodes('/Project/PropertyGroup/Version')
if ($versionNodes.Count -ne 1) { throw 'Expected one Version property in GW2Citadel.csproj.' }
$versionText = $versionNodes[0].InnerText.Trim()
$version = [version]$versionText
if ($version.Revision -lt 0 -or $version.ToString() -cne $versionText) {
    throw 'GW2Citadel requires a four-part numeric version, for example 0.2.9.6.'
}
if ($ExpectedVersion -and $ExpectedVersion -cne $versionText -and $ExpectedVersion -cne "v$versionText") {
    throw "The requested version $ExpectedVersion does not match $versionText in GW2Citadel.csproj."
}

$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
[IO.Directory]::CreateDirectory($destination) | Out-Null
$archiveName = "GW2Citadel-$versionText-win-x64.zip"
$archivePath = Join-Path $destination $archiveName
if (Test-Path -LiteralPath $archivePath) { throw "Release archive already exists: $archivePath" }

# Keep the portable install inventory aligned with StudioUpdateStage.
$publishFiles = @(
    'GW2Citadel.exe', 'GW2Citadel.dll', 'GW2Citadel.Protocol.dll', 'GW2Citadel.Ocr.dll',
    'GW2Citadel.deps.json', 'GW2Citadel.runtimeconfig.json', 'GW2Citadel-Self-Repair.ps1',
    'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll', 'trust/patcher2-signing-public.cer'
)
$documentFiles = @('README.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'docs/personal-meter.md', 'docs/wvw-map.md')

function Assert-Amd64Image([string]$Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Missing PE header in $Path" }
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
            throw "Expected a Windows x64 PE image in $Path"
        }
    } finally { $reader.Dispose() }
}

$jobName = 'GW2Citadel-release-' + [Guid]::NewGuid().ToString('N')
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$buildDir = Join-Path $tempRoot $jobName
$publish = Join-Path $buildDir 'publish'
$partial = Join-Path $destination ('.' + $jobName + '.tmp')
try {
    [IO.Directory]::CreateDirectory($buildDir) | Out-Null
    $options = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
        '--artifacts-path', (Join-Path $buildDir 'artifacts'), '-o', $publish, '-m:1', '-p:UseSharedCompilation=false')
    if ($NuGetConfig) { $options += "-p:RestoreConfigFile=$((Resolve-Path -LiteralPath $NuGetConfig).Path)" }
    & dotnet @options | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    $sources = @{}
    foreach ($relative in $publishFiles) { $sources[$relative] = Join-Path $publish $relative }
    foreach ($relative in $documentFiles) { $sources[$relative] = Join-Path $repo $relative }
    foreach ($entry in $sources.GetEnumerator()) {
        if (![IO.File]::Exists($entry.Value) -or (Get-Item -LiteralPath $entry.Value).Length -eq 0) {
            throw "Missing or empty portable file: $($entry.Key)"
        }
    }
    foreach ($file in Get-ChildItem -LiteralPath $publish -Recurse -File) {
        $relative = $file.FullName.Substring($publish.Length + 1).Replace('\', '/')
        if ($file.Extension -ine '.pdb' -and $publishFiles -cnotcontains $relative) {
            throw "Review the new published file before releasing: $relative"
        }
    }

    foreach ($name in 'GW2Citadel.exe', 'GW2Citadel.Ocr.dll') { Assert-Amd64Image $sources[$name] }
    foreach ($name in 'GW2Citadel.exe', 'GW2Citadel.dll') {
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($sources[$name])
        $number = [version]::new($info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart)
        if ($number -ne $version -or $info.ProductName -cne 'GW2Citadel') {
            throw "$name does not identify as GW2Citadel $versionText."
        }
    }
    $certificate = Get-FileHash -LiteralPath $sources['trust/patcher2-signing-public.cer'] -Algorithm SHA256
    if ($certificate.Hash -ne '54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638') {
        throw 'The packaged updater certificate differs from the studio pin.'
    }

    Add-Type -AssemblyName System.IO.Compression
    [string[]]$names = $sources.Keys
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $stamp = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $fileStream = [IO.File]::Open($partial, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $zip = [IO.Compression.ZipArchive]::new($fileStream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($name in $names) {
                $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $stamp
                $entry.ExternalAttributes = 0
                $target = $entry.Open()
                try {
                    $inputFile = [IO.File]::OpenRead($sources[$name])
                    try { $inputFile.CopyTo($target) } finally { $inputFile.Dispose() }
                } finally { $target.Dispose() }
            }
        } finally { $zip.Dispose() }

        $fileStream.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($fileStream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            if ($zip.Entries.Count -ne $names.Count) { throw 'Archive inventory verification failed.' }
            foreach ($name in $names) {
                $entry = $zip.GetEntry($name)
                if (!$entry) { throw "Expected $name in the ZIP." }
                $stream = $entry.Open()
                try { $packedHash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                finally { $stream.Dispose() }
                if ($packedHash -ne (Get-FileHash -LiteralPath $sources[$name] -Algorithm SHA256).Hash) {
                    throw "Packaged bytes differ for $name."
                }
            }
        } finally { $zip.Dispose() }
        $size = $fileStream.Length
        $fileStream.Position = 0
        $sha = (Get-FileHash -InputStream $fileStream -Algorithm SHA256).Hash.ToLowerInvariant()
    } finally { $fileStream.Dispose() }

    # Publish a complete verified archive, including when two jobs target the same version.
    [IO.File]::Move($partial, $archivePath)
    [pscustomobject]@{ Version = $versionText; ArchivePath = $archivePath; Bytes = $size; Sha256 = $sha }
} finally {
    if ([IO.File]::Exists($partial)) { [IO.File]::Delete($partial) }
    $resolved = [IO.Path]::GetFullPath($buildDir)
    if ([IO.Directory]::Exists($resolved) -and [IO.Path]::GetDirectoryName($resolved) -ieq $tempRoot -and
        [IO.Path]::GetFileName($resolved) -ceq $jobName) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
