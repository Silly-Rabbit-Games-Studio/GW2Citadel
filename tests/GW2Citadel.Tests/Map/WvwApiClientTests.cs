using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwApiClientTests
{
    [Fact]
    public void ParsesAccountWorldRankAndWorldName()
    {
        WvwAccountContext account = WvwApiClient.ParseAccount(
            "{\"world\":1001,\"wvw_rank\":987}",
            "{\"id\":1001,\"name\":\"Anvil Rock\"}");

        Assert.Equal(1001, account.WorldId);
        Assert.Equal("Anvil Rock", account.WorldName);
        Assert.Equal(987, account.WvwRank);
    }

    [Fact]
    public void ParsesWorldRestructuringTeamAndSelectedGuild()
    {
        WvwAccountContext account = WvwApiClient.ParseAccount(
            "{\"world\":1001,\"wvw\":{\"team_id\":11009,\"rank\":1525}}",
            "{\"id\":1001,\"name\":\"Anvil Rock\"}",
            "{\"team\":11009,\"guild\":\"guild-id\"}");

        Assert.Equal(11009, account.MatchmakingId);
        Assert.Equal("Abaddon's Prison", account.TeamName);
        Assert.Equal("guild-id", account.GuildId);
        Assert.Equal(1525, account.WvwRank);
        Assert.Equal("Anvil Rock", account.WorldName);
    }

    [Fact]
    public void ParsesMatchScoresWorldsAndObjectives()
    {
        const string json = """
        {"id":"1-2","all_worlds":{"red":[1001],"green":[2002],"blue":[3003]},
         "scores":{"red":10,"green":20,"blue":30},
         "maps":[{"objectives":[{"id":"38-11","type":"Camp","owner":"Red","last_flipped":"2026-08-09T12:00:00Z","claimed_by":"guild-id"}]}]}
        """;

        WvwMatchDocument match = WvwApiClient.ParseMatch(json);

        Assert.Equal("1-2", match.Id);
        Assert.Equal(20, match.Scores.Green);
        WvwObjectiveState objective = Assert.Single(match.Objectives);
        Assert.Equal(CompetitiveTeam.Red, objective.Owner);
        Assert.Equal("guild-id", objective.GuildId);
    }

    [Fact]
    public void ParsesSingleWorldIdsWhenAllWorldsIsAbsent()
    {
        const string json = """
        {"id":"1-2","worlds":{"red":1001,"green":2002,"blue":3003},
         "scores":{"red":10,"green":20,"blue":30}}
        """;

        WvwMatchDocument match = WvwApiClient.ParseMatch(json);
        Assert.Equal(CompetitiveTeam.Green,
            WvwMatchResolver.Resolve(2002, match, DateTimeOffset.UtcNow).AssignedTeam);
    }
}
