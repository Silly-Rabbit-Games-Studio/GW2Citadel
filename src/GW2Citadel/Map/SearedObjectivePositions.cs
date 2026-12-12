using System;
using System.Collections.Generic;
using System.Globalization;

namespace GW2Citadel.Map;

internal static class SearedObjectivePositions
{
    // The November 2026 beta reused Alpine objective coordinates. The floor polygons and
    // waypoints already use Seared geography. All three beta instances share a 2560x3584
    // layout and objective slot numbers. A later API coordinate or label wins immediately.
    private sealed record Anchor(string Type, int OldX, int OldY, int LabelX, int LabelY, int BadgeX, int BadgeY);

    // Badge centers measured on the original, unscaled annotated beta map:
    // https://wiki.guildwars2.com/wiki/File:Seared_Borderlands_map_(beta_1).jpg
    private static readonly Dictionary<int, Anchor> Anchors = new()
    {
        [32] = new("Keep", 2454, 2003, 2028, 1971, 2077, 1862), // East keep
        [33] = new("Keep", 237, 2079, 511, 1855, 320, 1798),     // West keep
        [37] = new("Keep", 1259, 1553, 1238, 1222, 1277, 1152),  // Garrison
        [35] = new("Tower", 891, 2461, 950, 2432, 902, 2346),
        [36] = new("Tower", 1783, 2532, 1597, 2497, 1638, 2554),
        [38] = new("Tower", 647, 1200, 698, 948, 678, 934),
        [40] = new("Tower", 1885, 1152, 1924, 802, 1968, 787),
        [34] = new("Camp", 1285, 3155, 1246, 2845, 1293, 3190),
        [39] = new("Camp", 1285, 350, 1248, 602, 1286, 662),
        [50] = new("Camp", 2218, 2625, 2164, 2536, 2109, 2438),
        [51] = new("Camp", 2228, 1290, 2134, 1260, 2144, 1312),
        [52] = new("Camp", 414, 1318, 482, 1247, 330, 1187),
        [53] = new("Camp", 464, 2579, 479, 2515, 448, 2426),
        [62] = new("Ruins", 1267, 2462, 1235, 2165, 1274, 2208),
        [63] = new("Ruins", 963, 2197, 1092, 2014, 1091, 2019),
        [64] = new("Ruins", 1061, 1825, 1173, 1831, 1088, 1808),
        [65] = new("Ruins", 1529, 1879, 1390, 1838, 1389, 1808),
        [66] = new("Ruins", 1564, 2234, 1413, 2069, 1446, 2019)
    };

    public static MapPoint? Resolve(int mapId, string objectiveId, string type, MapPoint? position, MapPoint? label)
    {
        MapPoint origin = mapId switch
        {
            1651 => new(5630, 11518), // Green, red and blue continent_rect minima from /v2/maps
            1652 => new(9214, 8958),
            1654 => new(12798, 10878),
            _ => MapPoint.Invalid
        };
        if (!origin.IsValid || position is not { } point || label is not { } sectorLabel) return position;
        string prefix = mapId.ToString(CultureInfo.InvariantCulture) + "-";
        if (!objectiveId.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(objectiveId.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ||
            !Anchors.TryGetValue(slot, out var anchor) || anchor.Type != type) return position;

        // The API rounds the same relative coordinate differently for each home instance.
        bool Near(MapPoint received, int x, int y) =>
            Math.Abs(received.X - origin.X - x) <= 0.65 && Math.Abs(received.Y - origin.Y - y) <= 0.65;
        return Near(point, anchor.OldX, anchor.OldY) && Near(sectorLabel, anchor.LabelX, anchor.LabelY)
            ? new MapPoint(origin.X + anchor.BadgeX, origin.Y + anchor.BadgeY) : position;
    }
}
