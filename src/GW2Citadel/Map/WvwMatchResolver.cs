using System;
using System.Linq;

namespace GW2Citadel.Map;

public static class WvwMatchResolver
{
    public static CompetitiveMapState Resolve(
        int accountWorldId,
        WvwMatchDocument document,
        DateTimeOffset updatedAt,
        int mapId = 0)
    {
        CompetitiveTeam team = document.Worlds.Red.Contains(accountWorldId)
            ? CompetitiveTeam.Red
            : document.Worlds.Green.Contains(accountWorldId)
                ? CompetitiveTeam.Green
                : document.Worlds.Blue.Contains(accountWorldId)
                    ? CompetitiveTeam.Blue
                    : CompetitiveTeam.None;
        var map = document.Maps.FirstOrDefault(candidate => candidate.Id == mapId);
        return new CompetitiveMapState(
            MapMode.Wvw,
            team == CompetitiveTeam.None ? "" : document.Id,
            team,
            team == CompetitiveTeam.None ? new WvwTeamScores(0, 0, 0) : document.Scores,
            team != CompetitiveTeam.None && map is not null ? map.Objectives : [],
            updatedAt,
            team == CompetitiveTeam.None ? "Current WvW team is not in this match." : "WVW API READY")
        {
            MapId = mapId,
            HomeTeamId = team == CompetitiveTeam.None ? 0 : map?.HomeTeamId ?? 0,
            FollowedTeamId = accountWorldId,
            HasLiveOwnership = team != CompetitiveTeam.None && map is not null
        };
    }
}
