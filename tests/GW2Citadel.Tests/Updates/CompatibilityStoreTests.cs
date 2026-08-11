using GW2Citadel.Updates;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class CompatibilityStoreTests
{
    [Fact]
    public void UnknownGw2BuildPausesCombatButLeavesSafeFeaturesAvailable()
    {
        var checkedAt = new DateTimeOffset(2026, 8, 11, 12, 30, 0, TimeSpan.Zero);

        CompatibilityDecision result = CompatibilityDecision.ForUnknownBuild(170001, checkedAt);

        Assert.Equal(ComponentState.Pending, result.Extension.State);
        Assert.False(result.Extension.CanRun);
        Assert.False(result.CompanionProtocol.CanRun);
        Assert.True(result.MumbleLink.CanRun);
        Assert.True(result.ApiCache.CanRun);
        Assert.True(result.RecognitionData.CanRun);
        Assert.True(result.ReportSchema.CanRun);
        Assert.All(result.Components.Values, component => Assert.Equal(checkedAt, component.CheckedAt));
    }

    [Fact]
    public void DecisionContainsExactlyTheEightNamedCompatibilityComponents()
    {
        CompatibilityDecision result = CompatibilityDecision.ForUnknownBuild(170001);

        Assert.Equal(
            new[]
            {
                "GW2 build",
                "official arcDPS",
                "owned extension",
                "companion protocol",
                "MumbleLink parser",
                "API/cache schema",
                "recognition data",
                "report schema"
            },
            result.Components.Keys);
        Assert.All(result.Components.Values, component =>
        {
            Assert.False(string.IsNullOrWhiteSpace(component.Reason));
            Assert.False(string.IsNullOrWhiteSpace(component.ObservedVersion));
            Assert.False(string.IsNullOrWhiteSpace(component.RequiredVersion));
        });
    }

    [Fact]
    public void StoreRoundTripsAllCompatibilityEvidence()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-compatibility-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "compatibility.json");
        try
        {
            var checkedAt = new DateTimeOffset(2026, 8, 11, 13, 45, 0, TimeSpan.Zero);
            CompatibilityDecision expected = CompatibilityDecision.ForUnknownBuild(170001, checkedAt);
            var store = new CompatibilityStore(path);

            store.Save(expected);
            CompatibilityDecision actual = store.LoadOrPending(999999, checkedAt.AddHours(1));

            Assert.Equal(expected, actual);
            Assert.Equal("170001", actual.Gw2Build.ObservedVersion);
            using JsonDocument persisted = JsonDocument.Parse(File.ReadAllText(path));
            Assert.False(persisted.RootElement.TryGetProperty("components", out _));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MalformedStoredDecisionFailsClosedForCombat()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-compatibility-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "compatibility.json");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(path, "{not-json");
            var store = new CompatibilityStore(path);

            CompatibilityDecision actual = store.LoadOrPending(170002);

            Assert.Equal(ComponentState.Pending, actual.Gw2Build.State);
            Assert.False(actual.OfficialArcDps.CanRun);
            Assert.False(actual.Extension.CanRun);
            Assert.True(actual.MumbleLink.CanRun);
            Assert.True(actual.ApiCache.CanRun);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void IncompleteStoredDecisionFailsClosedWithExactlyEightPendingComponents()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-compatibility-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "compatibility.json");
        Directory.CreateDirectory(root);
        try
        {
            var store = new CompatibilityStore(path);
            store.Save(CompatibleDecision());
            JsonObject incomplete = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            incomplete.Remove("reportSchema");
            File.WriteAllText(path, incomplete.ToJsonString());

            CompatibilityDecision actual = store.LoadOrPending(170003);

            Assert.Equal(8, actual.Components.Count);
            Assert.All(
                new[] { actual.Gw2Build, actual.OfficialArcDps, actual.Extension, actual.CompanionProtocol },
                component =>
                {
                    Assert.Equal(ComponentState.Pending, component.State);
                    Assert.False(component.CanRun);
                });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SavePreservesPendingProvidersAndSharedStateFields()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-compatibility-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "compatibility.json");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(path, """
                {
                  "schemaVersion": 1,
                  "pending": {
                    "providers": [
                      { "name": "official arcDPS", "stagedPath": "stage\\d3d11.dll", "sha256": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" },
                      { "name": "owned extension", "stagedPath": "stage\\arcdps_gw2citadel.dll", "sha256": "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB" }
                    ]
                  },
                  "scheduler": { "intervalMinutes": 20 }
                }
                """);
            var store = new CompatibilityStore(path);

            store.Save(CompatibleDecision());

            using JsonDocument persisted = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(2, persisted.RootElement.GetProperty("pending").GetProperty("providers").GetArrayLength());
            Assert.Equal(1, persisted.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(20, persisted.RootElement.GetProperty("scheduler").GetProperty("intervalMinutes").GetInt32());
            Assert.NotNull(store.Load());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SaveRejectsInvalidStateTimestampRunFlagAndRequiredStrings()
    {
        string path = Path.Combine(Path.GetTempPath(), "gw2citadel-compatibility-test-" + Guid.NewGuid().ToString("N"), "compatibility.json");
        var store = new CompatibilityStore(path);
        CompatibilityDecision baseline = CompatibleDecision();
        CompatibilityDecision[] invalid =
        {
            baseline with { Extension = baseline.Extension with { State = (ComponentState)999 } },
            baseline with { Extension = baseline.Extension with { CheckedAt = default } },
            baseline with { Extension = baseline.Extension with { CanRun = false } },
            baseline with { Extension = baseline.Extension with { Reason = "" } },
            baseline with { Extension = baseline.Extension with { ObservedVersion = " " } },
            baseline with { Extension = baseline.Extension with { RequiredVersion = "" } }
        };

        foreach (CompatibilityDecision decision in invalid)
            Assert.Throws<ArgumentException>(() => store.Save(decision));
    }

    private static CompatibilityDecision CompatibleDecision()
    {
        var checkedAt = new DateTimeOffset(2026, 8, 11, 14, 0, 0, TimeSpan.Zero);
        ComponentDecision Compatible(string observed, string required) =>
            new(ComponentState.Compatible, "Verified compatibility evidence.", observed, required, checkedAt, CanRun: true);
        return new CompatibilityDecision(
            Compatible("170001", "170001"),
            Compatible("2026-08-11", "2026-08-11"),
            Compatible("0.2.0-preview.13", "0.2.0-preview.13"),
            Compatible("2", "2"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"));
    }
}
