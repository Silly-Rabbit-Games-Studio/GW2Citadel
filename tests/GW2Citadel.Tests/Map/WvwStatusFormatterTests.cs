using System;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwStatusFormatterTests
{
    [Fact]
    public void FormatShowsWorldRankAssignedTeamScoresAndOwnership()
    {
        var account = new WvwAccountContext(1001, "Anvil Rock", 987, 11009, "Abaddon's Prison", "guild-id");
        var state = new CompetitiveMapState(
            MapMode.Wvw,
            "1-2",
            CompetitiveTeam.Blue,
            new WvwTeamScores(1234, 2345, 3456),
            [
                new WvwObjectiveState("1", "Camp", CompetitiveTeam.Blue),
                new WvwObjectiveState("2", "Tower", CompetitiveTeam.Blue),
                new WvwObjectiveState("3", "Keep", CompetitiveTeam.Red)
            ],
            DateTimeOffset.UtcNow,
            "READY") { MapId = 38, HasLiveOwnership = true, FollowedTeamId = 11009 };

        string text = string.Join("\n", WvwStatusFormatter.Format(account, state));

        Assert.Contains("Abaddon's Prison  |  Rank 987", text);
        Assert.Contains("Legacy world: Anvil Rock", text);
        Assert.Contains("Your team: BLUE", text);
        Assert.Contains("Score  R 1,234  G 2,345  B 3,456", text);
        Assert.Contains("Objectives  R 1  G 0  B 2", text);
        Assert.Contains("visible Guild Wars 2 map icons only", text);
    }
}
