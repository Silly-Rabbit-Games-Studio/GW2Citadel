using System;
using System.Text.Json.Serialization;

namespace GW2Citadel.MarkerMirror;

public enum MarkerKind
{
    Commander,
    PartyAndSquad,
    Mentor,
    SquadMarker,
    TeamRed,
    TeamGreen,
    TeamBlue
}

public enum MarkerCaptureRate { Low, Balanced, Smooth }

public sealed record VisibleMarkerSettings(
    bool Enabled = false,
    bool Commanders = true,
    bool PartyAndSquad = true,
    bool Mentors = true,
    bool SquadMarkers = true,
    MarkerCaptureRate Rate = MarkerCaptureRate.Balanced)
{
    [JsonIgnore]
    public TimeSpan CaptureInterval => Rate switch
    {
        MarkerCaptureRate.Low => TimeSpan.FromMilliseconds(500),
        MarkerCaptureRate.Smooth => TimeSpan.FromMilliseconds(100),
        _ => TimeSpan.FromMilliseconds(200)
    };
}
