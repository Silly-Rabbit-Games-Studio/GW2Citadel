using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MinimapRefreshPolicyTests
{
    [Fact]
    public void PositionRefreshTargetsTenFramesPerSecond()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(100), MinimapRefreshPolicy.PositionInterval);
    }

    [Theory]
    [InlineData(1000, 1000, 1050, 1000, 7, 7, false)]
    [InlineData(1000, 1000, 1130, 1000, 7, 7, true)]
    [InlineData(1000, 1000, 1000, 1000, 7, 6, true)]
    public void TilesReloadOnlyAfterMeaningfulMovementOrZoom(double oldX, double oldY, double newX, double newY, int oldZoom, int newZoom, bool expected)
    {
        Assert.Equal(expected, MinimapRefreshPolicy.ShouldReloadTiles(new MapPoint(oldX, oldY), new MapPoint(newX, newY), oldZoom, newZoom));
    }
}
