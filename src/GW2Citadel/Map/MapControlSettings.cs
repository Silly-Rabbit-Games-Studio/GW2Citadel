using System;
using GW2Citadel.MarkerMirror;

namespace GW2Citadel.Map;

public enum MapViewMode { Local, World, Zone }

public sealed record MapControlSettings(
    bool EventsEnabled = false,
    bool DailiesEnabled = false,
    bool WaypointsEnabled = true,
    bool LandmarksEnabled = true,
    bool VistasEnabled = true,
    bool HeroPointsEnabled = true,
    bool WvwObjectivesEnabled = true,
    int ReminderMinutes = 10,
    MapViewMode ViewMode = MapViewMode.Local)
{
    public VisibleMarkerSettings VisibleMarkers { get; init; } = new();

    private static readonly int[] ReminderChoices = [5, 10, 15, 30];

    public static int SnapReminderMinutes(int requested)
    {
        int closest = ReminderChoices[0];
        foreach (int choice in ReminderChoices)
            if (Math.Abs(choice - requested) < Math.Abs(closest - requested)) closest = choice;
        return closest;
    }

    public static int ClampResetMinutes(int requested) => Math.Clamp(requested, 1, 30);

    public static int ZoomFor(MapViewMode mode) => mode switch
    {
        MapViewMode.Local => 7,
        MapViewMode.World => 2,
        _ => 7
    };

    public static MapViewMode ToggleView(MapViewMode current) => current switch
    {
        MapViewMode.Local => MapViewMode.Zone,
        MapViewMode.Zone => MapViewMode.World,
        _ => MapViewMode.Local
    };
}
