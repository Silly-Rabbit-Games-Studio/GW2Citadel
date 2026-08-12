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
}
