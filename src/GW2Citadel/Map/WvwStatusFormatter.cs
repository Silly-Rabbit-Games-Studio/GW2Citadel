using System;
using System.Collections.Generic;
using System.Linq;

namespace GW2Citadel.Map;

public static class WvwStatusFormatter
{
    public static IReadOnlyList<string> Format(WvwAccountContext? account, CompetitiveMapState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.HasLiveOwnership)
            return ["WORLD VS. WORLD", state.Status, $"Objectives on this map: {state.Objectives.Count}  |  Ownership unavailable"];

        int red = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Red);
        int green = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Green);
        int blue = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Blue);
        var lines = new List<string> { "WORLD VS. WORLD" };
        if (account is not null && account.MatchmakingId == state.FollowedTeamId)
        {
            lines.Add($"{account.DisplayTeamName}  |  Rank {account.WvwRank}");
            lines.Add($"Legacy world: {account.WorldName}");
            lines.Add($"Your team: {TeamName(state.AssignedTeam)}  |  Match {state.MatchId}");
        }
        else
        {
            lines.Add($"Following {WvwApiClient.TeamName(state.FollowedTeamId)}  |  {TeamName(state.AssignedTeam)}  |  Match {state.MatchId}");
        }
        lines.Add($"Score  R {state.Scores.Red:N0}  G {state.Scores.Green:N0}  B {state.Scores.Blue:N0}");
        lines.Add($"Objectives  R {red}  G {green}  B {blue}");
        lines.Add("Live players: visible Guild Wars 2 map icons only");
        return lines;
    }

    public static string TeamName(CompetitiveTeam team) => team switch
    {
        CompetitiveTeam.Red => "RED",
        CompetitiveTeam.Green => "GREEN",
        CompetitiveTeam.Blue => "BLUE",
        _ => "UNASSIGNED"
    };
}
