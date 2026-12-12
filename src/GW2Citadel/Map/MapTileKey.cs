namespace GW2Citadel.Map;

public readonly record struct MapTileKey(int ContinentId, int Floor, int Zoom, int X, int Y)
{
    public bool IsValid => ContinentId > 0 && Floor >= 0 && Zoom >= 0 && X >= 0 && Y >= 0;
}
