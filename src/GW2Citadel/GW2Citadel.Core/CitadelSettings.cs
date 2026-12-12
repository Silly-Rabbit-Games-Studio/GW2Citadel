using GW2Citadel.MarkerMirror;
using GW2Citadel.Statistics;

namespace GW2Citadel.Core;

public sealed record CitadelSettings
{
    private VisibleMarkerSettings? _visibleMarkers = new();

    public CitadelSettings(
        bool ClickThrough = true,
        double Opacity = 0.92,
        string Profile = "Default",
        VisibleMarkerSettings? VisibleMarkers = null,
        ColumnDetailLevel ColumnDetail = ColumnDetailLevel.Essential)
    {
        this.ClickThrough = ClickThrough;
        this.Opacity = Opacity;
        this.Profile = Profile;
        this.VisibleMarkers = VisibleMarkers ?? new VisibleMarkerSettings();
        this.ColumnDetail = ColumnDetail;
    }

    public bool ClickThrough { get; init; }
    public double Opacity { get; init; }
    public string Profile { get; init; }
    public ColumnDetailLevel ColumnDetail { get; init; }
    public CombatChatRegion? PersonalChatRegion { get; init; }
    public int WvwFollowTeamId { get; init; }
    /// <summary>Game folder where the player installed the Citadel plugin; kept up to date automatically.</summary>
    public string? PluginGameFolder { get; init; }
    public VisibleMarkerSettings VisibleMarkers
    {
        get => _visibleMarkers ?? new VisibleMarkerSettings();
        init => _visibleMarkers = value ?? new VisibleMarkerSettings();
    }
}
