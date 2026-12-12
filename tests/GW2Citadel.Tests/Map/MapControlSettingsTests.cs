using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MapControlSettingsTests
{
    [Fact]
    public void EventsDefaultOffAndUsefulMapLayersDefaultOn()
    {
        var settings = new MapControlSettings();
        Assert.False(settings.EventsEnabled);
        Assert.False(settings.DailiesEnabled);
        Assert.True(settings.WaypointsEnabled);
        Assert.True(settings.LandmarksEnabled);
        Assert.True(settings.VistasEnabled);
        Assert.True(settings.HeroPointsEnabled);
        Assert.True(settings.WvwObjectivesEnabled);
        Assert.False(settings.VisibleMarkers.Enabled);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(8, 10)]
    [InlineData(14, 15)]
    [InlineData(29, 30)]
    [InlineData(40, 30)]
    public void ReminderSliderSnapsToSupportedLeadTimes(int requested, int expected)
    {
        Assert.Equal(expected, MapControlSettings.SnapReminderMinutes(requested));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(12, 12)]
    [InlineData(60, 30)]
    public void AutoResetSliderClampsToOneThroughThirty(int requested, int expected)
    {
        Assert.Equal(expected, MapControlSettings.ClampResetMinutes(requested));
    }

    [Theory]
    [InlineData(MapViewMode.Local, 7)]
    [InlineData(MapViewMode.World, 2)]
    public void ViewPresetSelectsExpectedZoom(MapViewMode mode, int expectedZoom)
    {
        Assert.Equal(expectedZoom, MapControlSettings.ZoomFor(mode));
    }

    [Theory]
    [InlineData(MapViewMode.Local, MapViewMode.Zone)]
    [InlineData(MapViewMode.Zone, MapViewMode.World)]
    [InlineData(MapViewMode.World, MapViewMode.Local)]
    public void ViewButtonCyclesThroughLocalZoneAndWorld(MapViewMode current, MapViewMode expected)
    {
        Assert.Equal(expected, MapControlSettings.ToggleView(current));
    }
}
