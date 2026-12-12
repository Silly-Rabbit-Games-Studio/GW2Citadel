using System;
using System.Numerics;

namespace GW2Citadel.Map;

public static class MapCoordinateConverter
{
    private const double InchesPerMeter = 39.3701;

    public static MapPoint ToContinent(Vector3 avatarMeters, MapMetadata map)
    {
        if (map.MapRect.Width == 0 || map.MapRect.Height == 0 ||
            map.ContinentRect.Width == 0 || map.ContinentRect.Height == 0)
        {
            return MapPoint.Invalid;
        }

        var mapX = avatarMeters.X * InchesPerMeter;
        var mapY = avatarMeters.Z * InchesPerMeter;
        var normalizedX = (mapX - map.MapRect.Min.X) / map.MapRect.Width;
        var normalizedY = (map.MapRect.Max.Y - mapY) / map.MapRect.Height;
        return new MapPoint(
            map.ContinentRect.Min.X + normalizedX * map.ContinentRect.Width,
            map.ContinentRect.Min.Y + normalizedY * map.ContinentRect.Height);
    }

    public static double FacingDegrees(Vector3 avatarFront)
    {
        if (avatarFront.X == 0 && avatarFront.Z == 0)
        {
            return 0;
        }

        var degrees = Math.Atan2(avatarFront.X, avatarFront.Z) * 180d / Math.PI;
        return degrees < 0 ? degrees + 360d : degrees;
    }
}
