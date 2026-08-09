using System;
using System.Collections.Generic;
using System.Linq;

namespace GW2Citadel.Map;

public static class WvwStatusFormatter
{
    public static IReadOnlyList<string> Format(WvwAccountContext account, CompetitiveMapState state)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(state);

        int red = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Red);
        int green = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Green);
        int blue = state.Objectives.Count(x => x.Owner == CompetitiveTeam.Blue);
        return
        [
            "WORLD VS. WORLD",
            $"{account.DisplayTeamName}  |  Rank {account.WvwRank}",
            $"Legacy world: {account.WorldName}",
            $"Your team: {TeamName(state.AssignedTeam)}  |  Match {state.MatchId}",
            $"Score  R {state.Scores.Red:N0}  G {state.Scores.Green:N0}  B {state.Scores.Blue:N0}",
            $"Objectives  R {red}  G {green}  B {blue}",
            "Live players: visible Guild Wars 2 map icons only"
        ];
    }

    public static string TeamName(CompetitiveTeam team) => team switch
    {
        CompetitiveTeam.Red => "RED",
        CompetitiveTeam.Green => "GREEN",
        CompetitiveTeam.Blue => "BLUE",
        _ => "UNASSIGNED"
    };
}
