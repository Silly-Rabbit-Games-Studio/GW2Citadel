using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace GW2Citadel.Updates;

public sealed class AddonMigrationPlanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GW2Citadel-plan-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void PlanBacksUpOnlyExactLegacyProviderNamesAndNeverTouchesD3d11()
    {
        Directory.CreateDirectory(_root);
        foreach (string name in AddonMigrationPlan.SupersededProviders)
            File.WriteAllText(Path.Combine(_root, name), "legacy:" + name);
        File.WriteAllText(Path.Combine(_root, "d3d11.dll"), "official arcDPS");
        File.WriteAllText(Path.Combine(_root, "arcdps_bridge.dll.old"), "lookalike");
        File.WriteAllText(Path.Combine(_root, "my_arcdps_healing_stats.dll"), "lookalike");

        AddonMigrationPlan plan = AddonMigrationPlan.Create(
            _root,
            Path.Combine(_root, "local-data"),
            new DateTimeOffset(2026, 8, 11, 20, 21, 22, TimeSpan.Zero));

        MigrationOperation[] backups = plan.Operations
            .Where(operation => operation.Kind == MigrationOperationKind.Backup)
            .ToArray();
        Assert.Equal(3, backups.Length);
        Assert.All(backups, operation =>
            Assert.Contains(Path.GetFileName(operation.Source), AddonMigrationPlan.SupersededProviders));
        Assert.DoesNotContain(plan.Operations, operation =>
            Path.GetFileName(operation.Source).Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.Operations, operation =>
            Path.GetFileName(operation.Source).EndsWith(".old", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.Operations, operation =>
            Path.GetFileName(operation.Source).StartsWith("my_", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LegacyHealingProviderRemainsActiveAndOutsideMigrationConsent()
    {
        Directory.CreateDirectory(_root);
        foreach (string name in new[]
        {
            "arcdps_bridge.dll",
            "arcdps_healing_stats.dll",
            "d3d9_arcdps_table.dll",
            "arcdps_unofficial_extras.dll"
        })
            File.WriteAllText(Path.Combine(_root, name), "legacy:" + name);

        AddonMigrationPlan plan = AddonMigrationPlan.Create(_root, Path.Combine(_root, "local-data"));

        Assert.DoesNotContain("arcdps_healing_stats.dll", AddonMigrationPlan.SupersededProviders);
        Assert.DoesNotContain(plan.Operations, operation =>
            Path.GetFileName(operation.Source).Equals("arcdps_healing_stats.dll", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("optional legacy healing", plan.BuildConsentSummary(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PlanSnapshotsEachDetectedProviderHashAndAllTransactionalPhases()
    {
        Directory.CreateDirectory(_root);
        string provider = Path.Combine(_root, "arcdps_bridge.dll");
        File.WriteAllText(provider, "known legacy bridge bytes");
        string expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(provider)));

        AddonMigrationPlan plan = AddonMigrationPlan.Create(
            _root,
            Path.Combine(_root, "local-data"),
            new DateTimeOffset(2026, 8, 11, 20, 21, 22, TimeSpan.Zero));

        MigrationOperation backup = Assert.Single(plan.Operations, operation =>
            operation.Kind == MigrationOperationKind.Backup);
        Assert.Equal(expectedHash, backup.Sha256);
        Assert.Equal("20260811T202122.000Z", Path.GetFileName(plan.MigrationRoot));
        Assert.Contains(plan.Operations, operation => operation.Kind == MigrationOperationKind.Install);
        Assert.Contains(plan.Operations, operation => operation.Kind == MigrationOperationKind.Validate);
        Assert.Contains(plan.Operations, operation => operation.Kind == MigrationOperationKind.Disable);
        Assert.Contains(plan.Operations, operation => operation.Kind == MigrationOperationKind.Rollback);
        Assert.True(
            Array.IndexOf(plan.Operations.ToArray(), plan.Operations.First(operation => operation.Kind == MigrationOperationKind.Validate)) <
            Array.IndexOf(plan.Operations.ToArray(), plan.Operations.First(operation => operation.Kind == MigrationOperationKind.Disable)));
    }

    [Fact]
    public void ConsentArtifactDurablyBindsTheExactPreviewedNamesAndHashes()
    {
        Directory.CreateDirectory(_root);
        string provider = Path.Combine(_root, "arcdps_bridge.dll");
        File.WriteAllText(provider, "approved bridge bytes");
        string expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(provider)));
        string updaterRoot = Path.Combine(_root, "updater");
        AddonMigrationPlan plan = AddonMigrationPlan.Create(_root, Path.Combine(_root, "local-data"));

        string consentPath = plan.WriteConsent(updaterRoot);

        Assert.Equal(Path.Combine(updaterRoot, "migration-consents"), Path.GetDirectoryName(consentPath));
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(consentPath));
        JsonElement root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(Path.GetFullPath(_root), root.GetProperty("addonDirectory").GetString());
        JsonElement consent = Assert.Single(root.GetProperty("providers").EnumerateArray());
        Assert.Equal("arcdps_bridge.dll", consent.GetProperty("name").GetString());
        Assert.Equal(expectedHash, consent.GetProperty("sha256").GetString());
    }

    [Fact]
    public void ConsentSummaryShowsEveryExactFilenameAndSha256BeforeApproval()
    {
        Directory.CreateDirectory(_root);
        string provider = Path.Combine(_root, "arcdps_bridge.dll");
        File.WriteAllText(provider, "visible consent bytes");
        string expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(provider)));
        AddonMigrationPlan plan = AddonMigrationPlan.Create(_root, Path.Combine(_root, "local-data"));

        string summary = plan.BuildConsentSummary();

        Assert.Contains("arcdps_bridge.dll", summary, StringComparison.Ordinal);
        Assert.Contains(expectedHash, summary, StringComparison.Ordinal);
        Assert.Contains("Official d3d11.dll is never migrated", summary, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
