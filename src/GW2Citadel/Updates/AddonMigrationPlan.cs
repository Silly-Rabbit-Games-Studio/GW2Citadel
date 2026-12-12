using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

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

    public string BuildConsentSummary()
    {
        MigrationOperation[] backups = Operations
            .Where(operation => operation.Kind == MigrationOperationKind.Backup)
            .ToArray();
        string exactFiles = string.Join(
            Environment.NewLine,
            backups.Select(operation =>
                $"- {Path.GetFileName(operation.Source)}{Environment.NewLine}  SHA-256: {operation.Sha256}"));
        return "GW2Citadel will back up these exact files and hashes:" +
            Environment.NewLine + Environment.NewLine + exactFiles +
            Environment.NewLine + Environment.NewLine +
            "It will verify and install the signed GW2Citadel extension first, validate x64 startup and protocol 2, then move only those approved providers out of the active folder. Any failure restores the prior layout. Official d3d11.dll is never migrated. ArcDPS Healing Stats remains an optional legacy healing provider and is not changed." +
            Environment.NewLine + Environment.NewLine + "Continue?";
    }

    public string WriteConsent(string? updaterRoot = null)
    {
        string root = Path.GetFullPath(updaterRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GW2Citadel",
            "Updater"));
        string consentRoot = Path.Combine(root, "migration-consents");
        Directory.CreateDirectory(consentRoot);
        string consentPath = Path.Combine(consentRoot, Guid.NewGuid().ToString("N") + ".json");
        string incomingPath = Path.Combine(consentRoot, ".consent-" + Guid.NewGuid().ToString("N") + ".tmp");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            addonDirectory = AddonDirectory,
            providers = Operations
                .Where(operation => operation.Kind == MigrationOperationKind.Backup)
                .Select(operation => new
                {
                    name = Path.GetFileName(operation.Source),
                    sha256 = operation.Sha256
                })
                .ToArray()
        });
        try
        {
            using (var stream = new FileStream(
                incomingPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(incomingPath, consentPath);
            return consentPath;
        }
        finally
        {
            if (File.Exists(incomingPath))
                File.Delete(incomingPath);
        }
    }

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
