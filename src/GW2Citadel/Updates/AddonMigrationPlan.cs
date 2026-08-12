using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace GW2Citadel.Updates;

public enum MigrationOperationKind
{
    Backup,
    Install,
    Validate,
    Disable,
    Rollback
}

public sealed record MigrationOperation(
    MigrationOperationKind Kind,
    string Source,
    string Destination,
    string? Sha256 = null);

public sealed class AddonMigrationPlan
{
    public static readonly string[] SupersededProviders =
    {
        "arcdps_bridge.dll",
        "arcdps_healing_stats.dll",
        "d3d9_arcdps_table.dll",
        "arcdps_unofficial_extras.dll"
    };

    private AddonMigrationPlan(
        string addonDirectory,
        string migrationRoot,
        IReadOnlyList<MigrationOperation> operations)
    {
        AddonDirectory = addonDirectory;
        MigrationRoot = migrationRoot;
        Operations = operations;
    }

    public string AddonDirectory { get; }
    public string MigrationRoot { get; }
    public IReadOnlyList<MigrationOperation> Operations { get; }

    public static AddonMigrationPlan Create(
        string addonDirectory,
        string? localApplicationData = null,
        DateTimeOffset? utcNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addonDirectory);
        string addonRoot = Path.GetFullPath(addonDirectory);
        if (!Directory.Exists(addonRoot))
            throw new DirectoryNotFoundException($"Guild Wars 2 add-on directory was not found: {addonRoot}");

        string localData = Path.GetFullPath(localApplicationData ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        DateTimeOffset timestamp = (utcNow ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string migrationRoot = Path.Combine(
            localData,
            "GW2Citadel",
            "Updater",
            "migrations",
            timestamp.ToString("yyyyMMdd'T'HHmmss.fff'Z'", CultureInfo.InvariantCulture));
        string backupRoot = Path.Combine(migrationRoot, "backup");
        string disabledRoot = Path.Combine(addonRoot, ".gw2citadel-disabled", Path.GetFileName(migrationRoot));
        var operations = new List<MigrationOperation>();

        foreach (string fileName in SupersededProviders)
        {
            string source = Path.Combine(addonRoot, fileName);
            if (!File.Exists(source))
                continue;
            string sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
            operations.Add(new(
                MigrationOperationKind.Backup,
                source,
                Path.Combine(backupRoot, fileName),
                sha256));
        }

        string extensionTarget = Path.Combine(addonRoot, "arcdps_gw2citadel.dll");
        operations.Add(new(
            MigrationOperationKind.Install,
            Path.Combine(migrationRoot, "staging", "arcdps_gw2citadel.dll"),
            extensionTarget));
        operations.Add(new(
            MigrationOperationKind.Validate,
            extensionTarget,
            "x64 arcDPS startup exports and companion protocol 2"));

        foreach (MigrationOperation backup in operations.ToArray())
        {
            if (backup.Kind != MigrationOperationKind.Backup)
                continue;
            operations.Add(new(
                MigrationOperationKind.Disable,
                backup.Source,
                Path.Combine(disabledRoot, Path.GetFileName(backup.Source)),
                backup.Sha256));
        }

        operations.Add(new(
            MigrationOperationKind.Rollback,
            backupRoot,
            addonRoot));
        return new AddonMigrationPlan(
            addonRoot,
            migrationRoot,
            new ReadOnlyCollection<MigrationOperation>(operations));
    }
}
