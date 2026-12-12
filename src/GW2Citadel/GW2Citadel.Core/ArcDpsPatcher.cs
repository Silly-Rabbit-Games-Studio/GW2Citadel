using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Core;

/// <summary>
/// Keeps official arcDPS (d3d11.dll) current without bundling it. The file always comes
/// straight from deltaconnected over HTTPS and must match the checksum published beside
/// it. A new build is staged in the app's data folder first, then swapped into the game
/// folder (with a dated backup) only while Guild Wars 2 is closed.
/// </summary>
public sealed class ArcDpsPatcher
{
    public const string OfficialFolder = "https://www.deltaconnected.com/arcdps/x64/";
    private const string DllName = CitadelPlugin.ArcDpsFileName;
    private readonly Func<string, CancellationToken, Task<byte[]>> _download;
    private readonly string _stagingFolder;

    public ArcDpsPatcher(Func<string, CancellationToken, Task<byte[]>> download, string stagingFolder)
    {
        _download = download ?? throw new ArgumentNullException(nameof(download));
        _stagingFolder = stagingFolder ?? throw new ArgumentNullException(nameof(stagingFolder));
    }

    public static ArcDpsPatcher CreateDefault()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GW2Citadel-ArcDpsPatcher");
        string data = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel", "arcdps");
        return new ArcDpsPatcher((url, token) => http.GetByteArrayAsync(url, token), data);
    }

    private string StagedPath => Path.Combine(_stagingFolder, DllName);

    /// <summary>Reads the official checksum file ("&lt;md5&gt;  d3d11.dll").</summary>
    public static string? ParseMd5Sum(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string first = text.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
        return first.Length == 32 && IsHex(first) ? first.ToLowerInvariant() : null;
    }

    private static bool IsHex(string value)
    {
        foreach (char c in value)
            if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    private static string Md5(byte[] bytes) => Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();

    private static bool LooksLikeX64Dll(byte[] bytes)
    {
        if (bytes.Length < 0x200 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z') return false;
        int pe = BitConverter.ToInt32(bytes, 0x3c);
        return pe > 0 && pe + 6 < bytes.Length &&
            bytes[pe] == (byte)'P' && bytes[pe + 1] == (byte)'E' &&
            BitConverter.ToUInt16(bytes, pe + 4) == 0x8664;
    }

    /// <summary>
    /// Downloads a newer official arcDPS into the staging folder when the game folder's copy
    /// differs from the published checksum. Returns true when a verified build is staged.
    /// </summary>
    public async Task<bool> StageIfNewerAsync(string gameFolder, bool installIfMissing, CancellationToken token)
    {
        if (!CitadelPlugin.IsGameFolder(gameFolder)) return false;
        string installed = Path.Combine(gameFolder, DllName);
        bool present = File.Exists(installed);
        if (!present && !installIfMissing) return false;

        byte[] sumBytes = await _download(OfficialFolder + DllName + ".md5sum", token).ConfigureAwait(false);
        string? expected = ParseMd5Sum(System.Text.Encoding.ASCII.GetString(sumBytes));
        if (expected is null) throw new InvalidDataException("arcDPS's published checksum could not be read.");

        if (present && Md5(File.ReadAllBytes(installed)) == expected) return false;
        if (File.Exists(StagedPath) && Md5(File.ReadAllBytes(StagedPath)) == expected) return true;

        byte[] dll = await _download(OfficialFolder + DllName, token).ConfigureAwait(false);
        if (Md5(dll) != expected) throw new InvalidDataException("The arcDPS download did not match its published checksum.");
        if (!LooksLikeX64Dll(dll)) throw new InvalidDataException("The arcDPS download is not a 64-bit Windows DLL.");

        Directory.CreateDirectory(_stagingFolder);
        string temp = StagedPath + ".partial";
        await File.WriteAllBytesAsync(temp, dll, token).ConfigureAwait(false);
        File.Move(temp, StagedPath, overwrite: true);
        return true;
    }

    /// <summary>
    /// Swaps a staged, verified arcDPS into the game folder while the game is closed.
    /// Returns the backup path, an empty string for a fresh install, or null when nothing was applied.
    /// </summary>
    public string? ApplyStaged(string gameFolder, Func<bool> isGameRunning, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(isGameRunning);
        if (!CitadelPlugin.IsGameFolder(gameFolder) || !File.Exists(StagedPath)) return null;
        if (isGameRunning()) return null;

        byte[] staged = File.ReadAllBytes(StagedPath);
        if (!LooksLikeX64Dll(staged)) { File.Delete(StagedPath); return null; }

        string target = Path.Combine(gameFolder, DllName);
        string temp = target + ".citadel-new";
        File.WriteAllBytes(temp, staged);
        string result = string.Empty;
        try
        {
            if (File.Exists(target))
            {
                result = target + ".citadel-backup-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                File.Replace(temp, target, result, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, target);
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        File.Delete(StagedPath);
        return result;
    }
}
