using System;
using GW2Citadel.Map;

namespace GW2Citadel.MarkerMirror;

public sealed class MarkerCoordinateMapper
{
    private const double AxisTolerance = 1e-6;

    public MapPoint ToContinent(
        MapPoint player,
        ScreenPoint offset,
        float rotation,
        float mapScale)
    {
        if (!player.IsValid ||
            !double.IsFinite(player.X) ||
            !double.IsFinite(player.Y) ||
            !double.IsFinite(offset.X) ||
            !double.IsFinite(offset.Y) ||
            !float.IsFinite(rotation) ||
            !float.IsFinite(mapScale) ||
            mapScale <= 0)
        {
            return MapPoint.Invalid;
        }

        double cosine = SnapAxis(Math.Cos(rotation));
        double sine = SnapAxis(Math.Sin(rotation));
        double continentX = player.X + ((offset.X * cosine) - (offset.Y * sine)) / mapScale;
        double continentY = player.Y + ((offset.X * sine) + (offset.Y * cosine)) / mapScale;

        return double.IsFinite(continentX) && double.IsFinite(continentY)
            ? new MapPoint(continentX, continentY)
            : MapPoint.Invalid;
    }

    private static double SnapAxis(double value) =>
        Math.Abs(value) < AxisTolerance ? 0 :
        Math.Abs(value - 1) < AxisTolerance ? 1 :
        Math.Abs(value + 1) < AxisTolerance ? -1 :
        value;
}
