using GW2Citadel.MarkerMirror;

namespace GW2Citadel.Core;

public sealed record CitadelSettings
{
    private VisibleMarkerSettings? _visibleMarkers = new();

    public CitadelSettings(
        bool ClickThrough = true,
        double Opacity = 0.92,
        string Profile = "Default",
        VisibleMarkerSettings? VisibleMarkers = null)
    {
        this.ClickThrough = ClickThrough;
        this.Opacity = Opacity;
        this.Profile = Profile;
        this.VisibleMarkers = VisibleMarkers ?? new VisibleMarkerSettings();
    }

    public bool ClickThrough { get; init; }
    public double Opacity { get; init; }
    public string Profile { get; init; }
    public VisibleMarkerSettings VisibleMarkers
    {
        get => _visibleMarkers ?? new VisibleMarkerSettings();
        init => _visibleMarkers = value ?? new VisibleMarkerSettings();
    }
}
