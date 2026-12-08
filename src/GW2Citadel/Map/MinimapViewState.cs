using System.Collections.Generic;
using GW2Citadel.Core;

namespace GW2Citadel.Map;

public readonly record struct SizeD(double Width, double Height);
public readonly record struct ScreenPoint(double X, double Y);
public sealed record TilePlacement(MapTileKey Key, double Left, double Top);

public sealed record MinimapViewState(
    string MapName,
    MapMode Mode,
    MapPoint PlayerContinent,
    ScreenPoint PlayerScreen,
    double FacingDegrees,
    int Zoom,
    string TyrianPhase,
    IReadOnlyList<TilePlacement> Tiles,
    MumbleLocationKey LocationKey = default)
{
    public double PixelsPerContinentUnit { get; init; } = 1;
    public double TilePixels { get; init; } = MinimapLayout.TileSize;
}
