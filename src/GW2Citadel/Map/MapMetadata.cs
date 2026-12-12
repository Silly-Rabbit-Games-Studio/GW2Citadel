namespace GW2Citadel.Map;

public readonly record struct MapPoint(double X, double Y, bool IsValid = true)
{
    public static MapPoint Invalid => new(0, 0, false);
}

public readonly record struct MapRectangle(MapPoint Min, MapPoint Max)
{
    public double Width => Max.X - Min.X;
    public double Height => Max.Y - Min.Y;
}

public sealed record MapMetadata(
    int Id,
    string Name,
    string Type,
    int DefaultFloor,
    int ContinentId,
    MapRectangle MapRect,
    MapRectangle ContinentRect)
{
    public int RegionId { get; init; }
}

public enum MapMode
{
    Pve,
    Pvp,
    Wvw
}
