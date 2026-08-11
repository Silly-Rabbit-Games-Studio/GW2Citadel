using GW2Citadel.Updates;
using System.Text.Json;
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
    public void MissingOrInvalidStoredDecisionFailsClosedForCombat()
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
}
