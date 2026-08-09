namespace GW2Citadel.Map;

public enum MapAffiliation
{
    Enemy,
    Ally,
    FriendlyPlayer,
    FriendlyNpc,
    Neutral
}

public sealed record MapMarker(string Label, MapPoint Position, MapAffiliation Affiliation);

public static class MapMarkerPalette
{
    public static string HexFor(MapAffiliation affiliation) => affiliation switch
    {
        MapAffiliation.Enemy => "#E5484D",
        MapAffiliation.Ally => "#5CC984",
        MapAffiliation.FriendlyPlayer or MapAffiliation.FriendlyNpc => "#FFFFFF",
        _ => "#E6B95C"
    };
}
