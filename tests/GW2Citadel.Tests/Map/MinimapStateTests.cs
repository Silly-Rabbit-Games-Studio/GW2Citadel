using GW2Citadel.Core;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MinimapStateTests
{
    [Theory]
    [InlineData(280, 140)]
    [InlineData(420, 210)]
    [InlineData(700, 350)]
    public void LayoutKeepsPlayerCentered(double size, double center)
    {
        MinimapViewState state = MinimapLayout.Build("Queensdale", MapMode.Pve, new MapPoint(16384, 16384), 20, 7, new SizeD(size, size), "Day");
        Assert.Equal(center, state.PlayerScreen.X, 6);
        Assert.Equal(center, state.PlayerScreen.Y, 6);
        Assert.NotEmpty(state.Tiles);
    }

    [Fact]
    public void ZoomIsClampedAndTileOffsetsFollowMovement()
    {
        var first = MinimapLayout.Build("Map", MapMode.Pve, new MapPoint(1024, 1024), 0, 99, new SizeD(420, 420), "Night");
        var second = MinimapLayout.Build("Map", MapMode.Pve, new MapPoint(1034, 1024), 0, 99, new SizeD(420, 420), "Night");
        Assert.Equal(MinimapLayout.MaximumZoom, first.Zoom);
        Assert.NotEqual(first.Tiles[0].Left, second.Tiles[0].Left);
    }

    [Fact]
    public void LayoutCarriesExactMumbleLocationKey()
    {
        var location = new MumbleLocationKey(1234, 38, 7001, 91);

        MinimapViewState view = MinimapLayout.Build(
            "Map",
            MapMode.Pve,
            new MapPoint(1024, 1024),
            0,
            7,
            new SizeD(420, 420),
            "Day",
            locationKey: location);

        Assert.Equal(location, view.LocationKey);
    }

    [Fact]
    public void RenderGenerationRejectsSupersededAndCancelledWork()
    {
        var generations = new RenderGenerationGate();
        long first = generations.Begin();
        long second = generations.Begin();

        Assert.False(generations.IsCurrent(first));
        Assert.True(generations.IsCurrent(second));

        generations.Cancel();
        Assert.False(generations.IsCurrent(second));
    }

    [Fact]
    public void RenderRequestGateCoalescesPositionTicksButSupersedesResizeAndLocationChanges()
    {
        var generations = new RenderGenerationGate();
        var location = new MumbleLocationKey(12, 34, 56, 78);
        var firstRequest = new RenderRequestKey(location, Zoom: 7, Width: 420, Height: 420);

        Assert.True(generations.TryBegin(firstRequest, out long first));
        Assert.False(generations.TryBegin(firstRequest, out _));

        var resized = firstRequest with { Width = 500 };
        Assert.True(generations.TryBegin(resized, out long second));
        Assert.False(generations.IsCurrent(first));
        Assert.True(generations.IsCurrent(second));

        generations.Complete(second);
        Assert.True(generations.TryBegin(resized, out long third));

        var nextInstance = resized with { LocationKey = location with { InstanceId = 79 } };
        Assert.True(generations.TryBegin(nextInstance, out long fourth));
        Assert.False(generations.IsCurrent(third));
        Assert.True(generations.IsCurrent(fourth));
    }

    [Theory]
    [InlineData(0, "Dawn")]
    [InlineData(10, "Day")]
    [InlineData(76, "Dusk")]
    [InlineData(90, "Night")]
    public void TyrianClockUsesTwoHourCycle(int minutes, string expected)
    {
        var cycleStart = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, TyrianClock.GetPhase(cycleStart.AddMinutes(minutes)));
    }

    [Theory]
    [InlineData(MapAffiliation.Enemy, "#E5484D")]
    [InlineData(MapAffiliation.Ally, "#5CC984")]
    [InlineData(MapAffiliation.FriendlyPlayer, "#FFFFFF")]
    [InlineData(MapAffiliation.FriendlyNpc, "#FFFFFF")]
    public void MarkerColorsMatchAffiliation(MapAffiliation affiliation, string expected)
    {
        Assert.Equal(expected, MapMarkerPalette.HexFor(affiliation));
    }
}
