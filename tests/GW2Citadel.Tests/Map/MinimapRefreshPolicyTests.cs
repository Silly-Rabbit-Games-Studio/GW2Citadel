using System.Numerics;
using GW2Citadel.Core;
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

    private static MumbleState Frame(uint tick, int map = 15, uint process = 42, bool connected = true) =>
        new(connected, tick, map, Vector3.Zero, Vector3.UnitZ, ProcessId: process);

    [Fact]
    public void EveryNewGameTickOnTheSameMapMovesTheMap()
    {
        Assert.True(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11), Frame(10), lastFollowTick: 10));
    }

    [Fact]
    public void SameTickIsNotDrawnTwice()
    {
        Assert.False(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11), Frame(10), lastFollowTick: 11));
    }

    [Fact]
    public void MapChangesAndDisconnectsWaitForTheFullUpdate()
    {
        Assert.False(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11, map: 50), Frame(10), 10));
        Assert.False(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11, process: 7), Frame(10), 10));
        Assert.False(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11, connected: false), Frame(10), 10));
        Assert.False(MinimapRefreshPolicy.ShouldFollowFrame(Frame(11), Frame(10, connected: false), 10));
    }
}
