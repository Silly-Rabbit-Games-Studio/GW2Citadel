using System;

namespace GW2Citadel.Map;

public static class MinimapRefreshPolicy
{
    public static readonly TimeSpan PositionInterval = TimeSpan.FromMilliseconds(100);
    public const double TileReloadDistancePixels = 96d;

    public static bool ShouldReloadTiles(MapPoint renderedPoint, MapPoint currentPoint, int renderedZoom, int currentZoom, int continentId = 1)
    {
        if (!renderedPoint.IsValid || !currentPoint.IsValid || renderedZoom != currentZoom) return true;
        double scale = MinimapLayout.TileScale(currentZoom, continentId);
        double dx = (currentPoint.X - renderedPoint.X) * scale;
        double dy = (currentPoint.Y - renderedPoint.Y) * scale;
        return Math.Sqrt(dx * dx + dy * dy) >= TileReloadDistancePixels;
    }
}
