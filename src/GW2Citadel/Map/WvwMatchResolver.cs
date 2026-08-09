using System;
using System.Linq;

namespace GW2Citadel.Map;

public static class WvwMatchResolver
{
    public static CompetitiveMapState Resolve(
        int accountWorldId,
        WvwMatchDocument document,
        DateTimeOffset updatedAt)
    {
        CompetitiveTeam team = document.Worlds.Red.Contains(accountWorldId)
            ? CompetitiveTeam.Red
            : document.Worlds.Green.Contains(accountWorldId)
                ? CompetitiveTeam.Green
                : document.Worlds.Blue.Contains(accountWorldId)
                    ? CompetitiveTeam.Blue
                    : CompetitiveTeam.None;
        return new CompetitiveMapState(
            MapMode.Wvw,
            document.Id,
            team,
            document.Scores,
            document.Objectives,
            updatedAt,
            team == CompetitiveTeam.None ? "NOT ASSIGNED" : "WVW API READY");
    }
}
