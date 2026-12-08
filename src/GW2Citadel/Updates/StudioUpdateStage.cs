using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Updates;

public sealed class StudioUpdateStage
{
    private const string Executable = "GW2Citadel.exe";
    private const string Certificate = "trust/patcher2-signing-public.cer";
    private const string CertificateSha256 = "54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638";
    private const long MaxZipSize = 32L * 1024 * 1024;
    private const long MaxExpandedSize = 64L * 1024 * 1024;
    private static readonly string[] Required = {
        Executable, "GW2Citadel.dll", "GW2Citadel.Protocol.dll", "GW2Citadel.Ocr.dll",
        "GW2Citadel.deps.json", "GW2Citadel.runtimeconfig.json", "GW2Citadel-Self-Repair.ps1", Certificate
    };
    private static readonly HashSet<string> Allowed = new(Required.Concat(new[] {
        "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll",
        "README.md", "LICENSE", "THIRD_PARTY_NOTICES.md", "docs/personal-meter.md", "docs/wvw-map.md"
    }), StringComparer.Ordinal);
    private readonly string _root;

    public StudioUpdateStage(string updatesRoot)
    {
        if (!Path.IsPathFullyQualified(updatesRoot)) throw new ArgumentException("Use an absolute updates directory.", nameof(updatesRoot));
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(updatesRoot));
        if (_root == Path.GetPathRoot(_root)) throw new ArgumentException("Use a dedicated updates directory.", nameof(updatesRoot));
    }

    public async Task<string> StageAsync(StudioRelease release, Func<string, CancellationToken, Task> download, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(download);
        if (release.Version is not { Revision: >= 0 } || release.Size is <= 0 or > MaxZipSize ||
            release.Sha256 is not { Length: 64 } || !release.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid studio release version, size or digest.");
        token.ThrowIfCancellationRequested();
        var digest = Convert.FromHexString(release.Sha256);
        var id = $"v{release.Version}-{Convert.ToHexString(digest)}";
        CheckPath(_root);
        Directory.CreateDirectory(_root);
        CheckPath(_root);
        using var stageLock = await LockAsync(Path.Combine(_root, id + ".lock"), token).ConfigureAwait(false);
        var zip = Path.Combine(_root, id + ".zip");
        if (!await MatchesArchiveAsync(zip, release.Size, digest, token).ConfigureAwait(false))
        {
            var incoming = Path.Combine(_root, ".download-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                await download(incoming, token).ConfigureAwait(false);
                if (!await MatchesArchiveAsync(incoming, release.Size, digest, token).ConfigureAwait(false))
                    throw new InvalidDataException("The downloaded ZIP does not match the size and SHA-256 published by the studio.");
                CheckPath(zip);
                File.Move(incoming, zip, overwrite: true);
            }
            finally { if (File.Exists(incoming)) File.Delete(incoming); }
        }

        // Check and unpack through the same read-only handle, including on cache hits.
        CheckPath(zip);
        using var stream = File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != release.Size || !digest.SequenceEqual(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)))
            throw new InvalidDataException("The cached studio ZIP changed during staging.");
        stream.Position = 0;
        var files = await ReadPackageAsync(stream, token).ConfigureAwait(false);

        // Never repair in place: an older copy may currently be running.
        for (int slot = 0; slot < 64; slot++)
        {
            token.ThrowIfCancellationRequested();
            string destination = Path.Combine(_root, slot == 0 ? id : $"{id}-{slot}");
            var attributes = Attributes(destination);
            if (attributes.HasValue)
            {
                if ((attributes.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory &&
                    await CanReuseAsync(destination, files, token).ConfigureAwait(false))
                {
                    CheckVersion(destination, release.Version);
                    return Path.Combine(destination, Executable);
                }
                continue;
            }

            string scratch = Path.Combine(_root, ".stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                foreach (var (relative, bytes) in files)
                {
                    token.ThrowIfCancellationRequested();
                    var path = Path.Combine(scratch, relative);
                    CheckPath(path);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await target.WriteAsync(bytes, token).ConfigureAwait(false);
                }
                if (!await MatchesDirectoryAsync(scratch, files, token).ConfigureAwait(false))
                    throw new InvalidDataException("The extracted portable files no longer match the verified ZIP.");
                CheckVersion(scratch, release.Version);
                token.ThrowIfCancellationRequested();
                Directory.Move(scratch, destination);
                return Path.Combine(destination, Executable);
            }
            finally
            {
                // Only remove entries owned by this unpublished transaction.
                if (Directory.Exists(scratch))
                {
                    CheckPath(scratch);
                    foreach (var name in files.Keys)
                    {
                        var path = Path.Combine(scratch, name);
                        CheckPath(path);
                        if (File.Exists(path)) File.Delete(path);
                    }
                    foreach (var name in new[] { "docs", "trust" })
                    {
                        var path = Path.Combine(scratch, name);
                        CheckPath(path);
                        if (Directory.Exists(path)) Directory.Delete(path);
                    }
                    Directory.Delete(scratch);
                }
            }
        }
        throw new IOException("No unused side-by-side directory is available for this release.");
    }

    private static async Task<Dictionary<string, byte[]>> ReadPackageAsync(Stream stream, CancellationToken token)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count > Allowed.Count + 2) throw new InvalidDataException("Unexpected ZIP inventory.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long expanded = 0;
        var end = new byte[1];
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = entry.FullName;
            bool directory = name is "trust/" or "docs/";
            int type = (entry.ExternalAttributes >> 16) & 0xF000;
            if (!seen.Add(name) || (!directory && !Allowed.Contains(name)) ||
                (type != 0 && type != (directory ? 0x4000 : 0x8000)) ||
                (entry.ExternalAttributes & (int)(FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                (!directory && (entry.ExternalAttributes & (int)FileAttributes.Directory) != 0))
                throw new InvalidDataException($"Unexpected ZIP entry: {name}");
            if (entry.Length < 0 || entry.Length > MaxZipSize || (expanded += entry.Length) > MaxExpandedSize ||
                (directory && entry.Length != 0) || (!directory && entry.Length == 0))
                throw new InvalidDataException("Invalid expanded ZIP size.");
            if (directory) continue;
            var bytes = new byte[checked((int)entry.Length)];
            using var content = entry.Open();
            await content.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            if (await content.ReadAsync(end, token).ConfigureAwait(false) != 0)
                throw new InvalidDataException("ZIP entry exceeded its declared length.");
            files.Add(name, bytes);
        }
        if (!Required.All(files.ContainsKey)) throw new InvalidDataException("The portable package is missing required files.");
        if (!Convert.ToHexString(SHA256.HashData(files[Certificate])).Equals(CertificateSha256, StringComparison.Ordinal))
            throw new InvalidDataException("The portable package contains an unexpected updater certificate.");
        return files;
    }

    private static async Task<bool> MatchesArchiveAsync(string path, long size, byte[] digest, CancellationToken token)
    {
        CheckPath(path);
        if (!File.Exists(path)) return false;
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return file.Length == size && digest.SequenceEqual(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
    }

    private static async Task<bool> MatchesDirectoryAsync(string root, Dictionary<string, byte[]> expected, CancellationToken token)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        var found = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryPop(out var folder))
        {
            CheckPath(folder);
            foreach (string path in Directory.EnumerateFileSystemEntries(folder))
            {
                token.ThrowIfCancellationRequested();
                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    if (!expected.Keys.Any(name => name.StartsWith(relative + "/", StringComparison.Ordinal))) return false;
                    pending.Push(path);
                    continue;
                }
                if (!expected.TryGetValue(relative, out var bytes) || !found.Add(relative)) return false;
                using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (input.Length != bytes.Length || !SHA256.HashData(bytes).SequenceEqual(await SHA256.HashDataAsync(input, token).ConfigureAwait(false)))
                    return false;
            }
        }
        return found.Count == expected.Count;
    }

    private static async Task<bool> CanReuseAsync(string root, Dictionary<string, byte[]> expected, CancellationToken token)
    {
        try { return await MatchesDirectoryAsync(root, expected, token).ConfigureAwait(false); }
        catch (IOException) { return false; } // A file may be locked, missing, or altered mid-check.
        catch (UnauthorizedAccessException) { return false; }
    }

    private static void CheckVersion(string folder, Version required)
    {
        // Windows' version-resource API otherwise silently reports empty fields
        // when a valid executable lives below a long user-profile path.
        string path = Path.Combine(folder, Executable);
        if (!path.StartsWith(@"\\?\", StringComparison.Ordinal))
            path = path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
        var info = FileVersionInfo.GetVersionInfo(path);
        if (info.ProductName != "GW2Citadel" || new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart) != required)
            throw new InvalidDataException("The portable executable does not match the advertised GW2Citadel version.");
    }

    private static async Task<FileStream> LockAsync(string path, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            CheckPath(path);
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }
    }

    private static void CheckPath(string path)
    {
        for (string? part = Path.GetFullPath(path); part != null; part = Path.GetDirectoryName(part))
            if (Attributes(part)?.HasFlag(FileAttributes.ReparsePoint) == true)
                throw new InvalidDataException("Update staging cannot follow a symbolic link or junction.");
    }

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
