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
