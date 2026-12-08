using System;
using System.Collections.Generic;
using GW2Citadel.Core;

namespace GW2Citadel.Map;

public static class MinimapLayout
{
    public const int MinimumZoom = 0;
    public const int MaximumZoom = 8;
    public const int TileSize = 256;

    public static int MaximumZoomFor(int continentId) => continentId == 2 ? 6 : MaximumZoom;

    public static MapRectangle ContinentBounds(int continentId) => new(new MapPoint(0, 0),
        continentId == 2 ? new MapPoint(16384, 16384) : new MapPoint(81920, 114688));

    public static double TileScale(int zoom, int continentId) =>
        Math.Pow(2, zoom - (continentId == 2 ? 6 : 7));

    private static double AvailableScale(MapRectangle bounds, SizeD viewport) =>
        Math.Min(Math.Max(1, viewport.Width - 24) / Math.Max(1, bounds.Width),
            Math.Max(1, viewport.Height - 24) / Math.Max(1, bounds.Height));

    public static int FitZoom(MapRectangle bounds, SizeD viewport, int continentId)
    {
        double fittingScale = AvailableScale(bounds, viewport);
        for (int z = MaximumZoomFor(continentId); z > MinimumZoom; z--)
            if (TileScale(z, continentId) <= fittingScale) return z;
        return MinimumZoom;
    }

    public static MinimapViewState Build(string mapName, MapMode mode, MapPoint player, double facingDegrees, int zoom, SizeD viewport, string phase, int continentId = 1, int floor = 1, MumbleLocationKey locationKey = default, MapPoint? viewCenter = null, MapRectangle? fitBounds = null)
    {
        zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoomFor(continentId));
        double tileScale = TileScale(zoom, continentId);
        double scale = fitBounds is { } bounds ? Math.Min(tileScale, AvailableScale(bounds, viewport)) : tileScale;
        double tilePixels = TileSize * scale / tileScale;
        MapPoint camera = viewCenter ?? player;
        double worldX = camera.X * scale;
        double worldY = camera.Y * scale;
        var center = new ScreenPoint(viewport.Width / 2d, viewport.Height / 2d);
        var continent = ContinentBounds(continentId);
        int firstX = (int)Math.Floor((worldX - center.X) / tilePixels);
        int lastX = Math.Min((int)Math.Floor((worldX + center.X) / tilePixels),
            (int)Math.Ceiling(continent.Width * tileScale / TileSize) - 1);
        int firstY = (int)Math.Floor((worldY - center.Y) / tilePixels);
        int lastY = Math.Min((int)Math.Floor((worldY + center.Y) / tilePixels),
            (int)Math.Ceiling(continent.Height * tileScale / TileSize) - 1);
        var tiles = new List<TilePlacement>();
        for (int y = Math.Max(0, firstY); y <= lastY; y++)
        for (int x = Math.Max(0, firstX); x <= lastX; x++)
            tiles.Add(new TilePlacement(new MapTileKey(continentId, floor, zoom, x, y), center.X + x * tilePixels - worldX, center.Y + y * tilePixels - worldY));
        var screen = new ScreenPoint(center.X + (player.X - camera.X) * scale, center.Y + (player.Y - camera.Y) * scale);
        return new MinimapViewState(mapName, mode, player, screen, facingDegrees, zoom, phase, tiles, locationKey)
        {
            PixelsPerContinentUnit = scale, TilePixels = tilePixels
        };
    }
}
