using System;
using GW2Citadel.Core;

namespace GW2Citadel.Map;

public static class MinimapRefreshPolicy
{
    public static readonly TimeSpan PositionInterval = TimeSpan.FromMilliseconds(100);
    public const double TileReloadDistancePixels = 96d;

    /// <summary>
    /// True when a per-frame position read should move the map: the game is connected,
    /// still on the location the status loop last saw (map changes go through the full
    /// update), and Mumble Link has a new tick since the last frame we drew.
    /// </summary>
    public static bool ShouldFollowFrame(MumbleState frame, MumbleState lastFull, uint lastFollowTick) =>
        frame.IsConnected && lastFull.IsConnected &&
        frame.LocationKey == lastFull.LocationKey &&
        frame.UiTick != lastFollowTick;

    public static bool ShouldReloadTiles(MapPoint renderedPoint, MapPoint currentPoint, int renderedZoom, int currentZoom, int continentId = 1)
    {
        if (!renderedPoint.IsValid || !currentPoint.IsValid || renderedZoom != currentZoom) return true;
        double scale = MinimapLayout.TileScale(currentZoom, continentId);
        double dx = (currentPoint.X - renderedPoint.X) * scale;
        double dy = (currentPoint.Y - renderedPoint.Y) * scale;
        return Math.Sqrt(dx * dx + dy * dy) >= TileReloadDistancePixels;
    }
}
