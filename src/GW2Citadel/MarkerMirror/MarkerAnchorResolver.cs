using System;
using GW2Citadel.Core;
using GW2Citadel.Map;

namespace GW2Citadel.MarkerMirror;

public static class MarkerAnchorResolver
{
    public static MapPoint Resolve(MumbleState state, MapMetadata? metadata)
    {
        if (metadata is { } current && current.Id == state.MapId)
        {
            MapPoint converted = MapCoordinateConverter.ToContinent(state.AvatarPosition, current);
            if (IsFinite(converted))
            {
                return converted;
            }
        }

        if (!state.HasReliableContinentCoordinates ||
            !double.IsFinite(state.PlayerContinentX) ||
            !double.IsFinite(state.PlayerContinentY))
        {
            return MapPoint.Invalid;
        }

        return new MapPoint(state.PlayerContinentX, state.PlayerContinentY);
    }

    private static bool IsFinite(MapPoint point) =>
        point.IsValid && double.IsFinite(point.X) && double.IsFinite(point.Y);
}
