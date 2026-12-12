using Xunit;

namespace GW2Citadel.Tests;

public sealed class AssemblySmokeTests
{
    [Fact]
    public void OverlayAssemblyLoads() =>
        Assert.NotNull(typeof(GW2Citadel.StatisticsWindow).Assembly);

    [Fact]
    public void UpdateStatusWindowShipsInTheOverlayAssembly() =>
        Assert.Equal(
            typeof(GW2Citadel.OverlayWindow).Assembly,
            typeof(GW2Citadel.UpdateStatusWindow).Assembly);

    [Fact]
    public void AllGoodNoticesAutoHideButDecisionsAndProblemsStay()
    {
        var verified = GW2Citadel.Updates.UpdateNotification.ForCompatibility(
            GW2Citadel.Updates.CompatibilityDecision.ForBuiltInPlugin());
        Assert.Equal("Combat compatibility verified", verified.Title);
        Assert.True(GW2Citadel.UpdateStatusWindow.IsAllGood(verified));
        Assert.True(GW2Citadel.UpdateStatusWindow.IsAllGood(GW2Citadel.Updates.UpdateNotification.ForInstalled()));
        Assert.False(GW2Citadel.UpdateStatusWindow.IsAllGood(
            GW2Citadel.Updates.UpdateNotification.ForOfficialArcDps("1.0")));
        Assert.False(GW2Citadel.UpdateStatusWindow.IsAllGood(
            GW2Citadel.Updates.UpdateNotification.ForActionRequired("Fix me")));
        Assert.False(GW2Citadel.UpdateStatusWindow.IsAllGood(
            GW2Citadel.Updates.UpdateNotification.ForRolledBack()));
    }

    [Fact]
    public void UpdateStatusUsesCompleteNotificationIdentityForToasts()
    {
        var first = GW2Citadel.Updates.UpdateNotification.ForActionRequired("First action");
        var changed = GW2Citadel.Updates.UpdateNotification.ForActionRequired("Second action");

        Assert.True(GW2Citadel.UpdateStatusWindow.ShouldShowTransition(first, changed));
        Assert.False(GW2Citadel.UpdateStatusWindow.ShouldShowTransition(changed, changed with { }));
    }

    [Fact]
    public void UpdateStatusToastsAnUnacknowledgedDurableResultAfterRestart()
    {
        var installed = GW2Citadel.Updates.UpdateNotification.ForInstalled();

        Assert.True(GW2Citadel.UpdateStatusWindow.ShouldShowTransition(
            previous: null,
            installed,
            hasUnacknowledgedResult: true));
    }

    [Fact]
    public void CompatibilityWarningStaysPersistentWhileResultUsesToastChannel()
    {
        var pending = GW2Citadel.Updates.UpdateNotification.ForCompatibility(
            GW2Citadel.Updates.CompatibilityDecision.ForUnknownBuild(170002));
        var result = GW2Citadel.Updates.UpdateNotification.ForRolledBack();

        Assert.Same(result, GW2Citadel.UpdateStatusWindow.SelectTransition(null, pending, result));
        Assert.Equal(GW2Citadel.Updates.UpdateNotificationKind.CompatibilityPending, pending.Kind);
    }
}
