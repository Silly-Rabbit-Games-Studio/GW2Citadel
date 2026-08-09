using System;
using System.Collections.Generic;
using GW2Citadel.Core;

namespace GW2Citadel.Map;

public static class MinimapLayout
{
    public const int MinimumZoom = 0;
    public const int MaximumZoom = 7;
    public const int TileSize = 256;

    public static MinimapViewState Build(string mapName, MapMode mode, MapPoint player, double facingDegrees, int zoom, SizeD viewport, string phase, int continentId = 1, int floor = 1, MumbleLocationKey locationKey = default)
    {
        zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoom);
        double scale = Math.Pow(2, zoom - MaximumZoom);
        double worldX = player.X * scale;
        double worldY = player.Y * scale;
        var center = new ScreenPoint(viewport.Width / 2d, viewport.Height / 2d);
        int firstX = (int)Math.Floor((worldX - center.X) / TileSize);
        int lastX = (int)Math.Floor((worldX + center.X) / TileSize);
        int firstY = (int)Math.Floor((worldY - center.Y) / TileSize);
        int lastY = (int)Math.Floor((worldY + center.Y) / TileSize);
        var tiles = new List<TilePlacement>();
        for (int y = Math.Max(0, firstY); y <= lastY; y++)
        for (int x = Math.Max(0, firstX); x <= lastX; x++)
            tiles.Add(new TilePlacement(new MapTileKey(continentId, floor, zoom, x, y), center.X + x * TileSize - worldX, center.Y + y * TileSize - worldY));
        return new MinimapViewState(mapName, mode, player, center, facingDegrees, zoom, phase, tiles, locationKey);
    }
}
