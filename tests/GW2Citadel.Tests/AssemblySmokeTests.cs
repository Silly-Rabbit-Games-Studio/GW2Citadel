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
}
