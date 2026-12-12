using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace GW2Citadel.Core;

public enum CitadelPluginState
{
    GameNotFound,
    NotInstalled,
    UpToDate,
    DifferentVersion
}

public sealed record CitadelPluginStatus(bool ArcDpsFound, CitadelPluginState Plugin);

/// <summary>
/// The Citadel arcDPS plugin is built into the app (an embedded resource), so players
/// never download it separately. Installing writes it next to arcDPS in the game folder,
/// keeping a dated backup of any previous copy.
/// </summary>
public static class CitadelPlugin
{
    public const string FileName = "arcdps_gw2citadel.dll";
    public const string ArcDpsFileName = "d3d11.dll";
    public const string ArcDpsOfficialPage = "https://www.deltaconnected.com/arcdps/";
    private const string ResourceName = "GW2Citadel.Plugin.arcdps_gw2citadel.dll";

    public static byte[]? ReadBundled()
    {
        using Stream? stream = typeof(CitadelPlugin).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return null;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static bool IsGameFolder(string folder) =>
        !string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, "Gw2-64.exe"));

    public static CitadelPluginStatus Check(string folder, byte[] bundled)
    {
        ArgumentNullException.ThrowIfNull(bundled);
        if (!IsGameFolder(folder))
            return new CitadelPluginStatus(false, CitadelPluginState.GameNotFound);
        bool arcDps = File.Exists(Path.Combine(folder, ArcDpsFileName));
        string installed = Path.Combine(folder, FileName);
        if (!File.Exists(installed))
            return new CitadelPluginStatus(arcDps, CitadelPluginState.NotInstalled);
        bool same = SHA256.HashData(File.ReadAllBytes(installed)).AsSpan()
            .SequenceEqual(SHA256.HashData(bundled));
        return new CitadelPluginStatus(arcDps, same ? CitadelPluginState.UpToDate : CitadelPluginState.DifferentVersion);
    }

    /// <summary>Installs or updates the plugin. Returns the backup path, if a previous copy was kept.</summary>
    public static string? Install(string folder, byte[] bundled, Func<bool> isGameRunning, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bundled);
        ArgumentNullException.ThrowIfNull(isGameRunning);
        if (bundled.Length == 0) throw new InvalidDataException("This copy of the app has no built-in plugin.");
        if (!IsGameFolder(folder)) throw new DirectoryNotFoundException("Guild Wars 2 was not found in that folder.");
        if (isGameRunning())
            throw new InvalidOperationException("Close Guild Wars 2 first. The plugin can't be replaced while the game is running.");

        string target = Path.Combine(folder, FileName);
        string temp = target + ".citadel-new";
        File.WriteAllBytes(temp, bundled);
        string? backup = null;
        try
        {
            if (File.Exists(target))
            {
                if (SHA256.HashData(File.ReadAllBytes(target)).AsSpan().SequenceEqual(SHA256.HashData(bundled)))
                {
                    File.Delete(temp);
                    return null;
                }
                backup = target + ".citadel-backup-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                File.Replace(temp, target, backup, ignoreMetadataErrors: true);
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
        return backup;
    }

    /// <summary>
    /// Keeps an already-installed plugin in step with the one built into this app version.
    /// Does nothing when the player never installed it, when it is current, or while the
    /// game is running (it will try again next time). Returns true when it replaced the plugin.
    /// </summary>
    public static bool TryAutoUpdate(string? folder, byte[]? bundled, Func<bool> isGameRunning, DateTimeOffset now)
    {
        if (folder is null || bundled is null || bundled.Length == 0) return false;
        if (Check(folder, bundled).Plugin != CitadelPluginState.DifferentVersion) return false;
        if (isGameRunning()) return false;
        Install(folder, bundled, isGameRunning, now);
        return true;
    }
}
