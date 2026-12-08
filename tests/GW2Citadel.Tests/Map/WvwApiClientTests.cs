using GW2Citadel.Map;
using System.Net;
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
    public void MissingCurrentAssignmentDoesNotReuseTheAccountWorldOrAnOlderTeam()
    {
        var account = WvwApiClient.ParseAccount(
            """{"world":1001,"wvw":{"team_id":11009}}""", """{"name":"Anvil Rock"}""", """{"team":null}""");
        Assert.Equal(0, account.MatchmakingId);
    }

    [Fact]
    public void ParsesMatchScoresWorldsAndObjectives()
    {
        const string json = """
        {"id":"1-2","all_worlds":{"red":[1001],"green":[2002],"blue":[3003]},
         "scores":{"red":10,"green":20,"blue":30},
         "maps":[{"id":38,"objectives":[{"id":"38-11","type":"Camp","owner":"Red","last_flipped":"2026-08-09T12:00:00Z","claimed_by":"guild-id"}]}]}
        """;

        WvwMatchDocument match = WvwApiClient.ParseMatch(json);

        Assert.Equal("1-2", match.Id);
        Assert.Equal(20, match.Scores.Green);
        var map = Assert.Single(match.Maps);
        Assert.Equal(38, map.Id);
        WvwObjectiveState objective = Assert.Single(map.Objectives);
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

    private const string Catalog = """
        [{"id":"38-9","map_id":38,"name":"Stonemist Castle","type":"Castle","coord":[10606.3,14580.3,-1536.93],"label_coord":[1,2]},
         {"id":"1654-33","map_id":1654,"name":"Ascension Bay","type":"Keep","coord":[13035.1,12956.6,-300.694]},
         {"id":"38-123","map_id":38,"name":"Molevekian Delve","type":"Mercenary","label_coord":[9833.51,14245.6]},
         {"id":"38-999","map_id":38,"name":"No position","type":"Camp"}]
        """;
    private const string Match = """
        {"id":"1-2","all_worlds":{"red":[1001],"green":[11009],"blue":[11001]},
         "scores":{"red":10,"green":20,"blue":30},
         "maps":[{"id":1654,"objectives":[{"id":"1654-33","type":"Keep","owner":"Red"}]},
                 {"id":38,"objectives":[{"id":"38-9","type":"Castle","owner":"Blue"}]}]}
        """;
    private static readonly WvwAccountContext Assigned = new(1001, "Anvil Rock", 1, 11009);

    [Fact]
    public async Task PublicMatchListFindsCurrentTeamsAmongLegacyWorldsAndFollowsMoogoolooWithoutAKey()
    {
        var handler = new WvwHandler
        {
            OverviewJson = """
                [{"id":"1-2","all_worlds":{"red":[1001,11008],"blue":[11001,1002],"green":[1003,11005]}},
                 {"id":"2-2","all_worlds":{"red":[12006],"blue":[12001],"green":[12999]}},
                 {"id":"partial","all_worlds":{"red":[1000],"blue":[11005],"green":[11001]}}]
                """,
            MatchJson = Match.Replace("[1001]", "[1001,11008]").Replace("[11009]", "[11005]")
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var client = new WvwApiClient(http);
        var choices = await client.LoadMatchChoicesAsync(default);
        Assert.Equal(2, choices.Count);
        var matchup = choices.First();
        Assert.Equal("1-2", matchup.MatchId);
        Assert.Equal("Dwayna's Temple", matchup.RedTeamName);
        Assert.Equal("Moogooloo", matchup.BlueTeamName);
        Assert.Equal("Tombs of Drascir", matchup.GreenTeamName);
        Assert.Equal("Palawadan", choices.Last().RedTeamName);
        Assert.Equal("WvW Team 12999", choices.Last().GreenTeamName);
        var state = await client.LoadMapForTeamAsync(38, matchup.BlueTeamId, default);
        Assert.True(state.HasLiveOwnership);
        Assert.Equal(11001, state.FollowedTeamId);
        Assert.Equal(CompetitiveTeam.Blue, state.AssignedTeam);
        var text = string.Join("\n", WvwStatusFormatter.Format(null, state));
        Assert.Contains("Following Moogooloo", text);
        Assert.Contains("Match 1-2", text);
        Assert.DoesNotContain("Rank", text);
        Assert.DoesNotContain("Your team", text);
        Assert.DoesNotContain("Legacy world", text);
    }

    [Fact]
    public async Task JoinsOnlyTheActiveMatchMapToItsOwnNamesAndContinentCoordinates()
    {
        var handler = new WvwHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var client = new WvwApiClient(http);
        var battleground = await client.LoadMapAsync(38, Assigned, default);
        var borderland = await client.LoadMapAsync(1654, Assigned, default);
        var castle = Assert.Single(battleground.Objectives);
        Assert.Equal("Stonemist Castle", castle.Name);
        Assert.Equal(new MapPoint(10606.3, 14580.3), castle.Position);
        Assert.False(castle.IsLabelPosition);
        Assert.Equal(CompetitiveTeam.Blue, castle.Owner);
        Assert.Equal(CompetitiveTeam.Green, battleground.AssignedTeam);
        var keep = Assert.Single(borderland.Objectives);
        Assert.Equal("Ascension Bay", keep.Name);
        Assert.Equal(new MapPoint(13035.1, 12956.6), keep.Position);
        Assert.Equal(1654, keep.MapId);
        Assert.True(borderland.HasLiveOwnership);
        Assert.Equal(1, handler.CatalogCalls);
        Assert.Equal(2, handler.MatchCalls);
    }

    [Fact]
    public async Task NoTeamOrNoKeyUsesPublicLocationsWithoutALegacyWorldLookup()
    {
        var handler = new WvwHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var client = new WvwApiClient(http);
        foreach (var account in new WvwAccountContext?[] {null, new(1001, "Anvil Rock", 1)})
        {
            var state = await client.LoadMapAsync(38, account, default);
            Assert.False(state.HasLiveOwnership);
            Assert.Empty(state.MatchId);
            Assert.All(state.Objectives, objective => Assert.Equal(CompetitiveTeam.None, objective.Owner));
            Assert.Equal(3, state.Objectives.Count);
            Assert.Null(state.Objectives.Single(x => x.Id == "38-999").Position);
            var mercenaryCamp = state.Objectives.Single(x => x.Id == "38-123");
            Assert.Equal(new MapPoint(9833.51, 14245.6), mercenaryCamp.Position);
            Assert.True(mercenaryCamp.IsLabelPosition);
            Assert.Contains(WvwStatusFormatter.Format(account, state), line => line.Contains("Ownership unavailable"));
        }
        Assert.Equal(0, handler.MatchCalls);
        Assert.Equal(1, handler.CatalogCalls);
    }

    [Theory]
    [InlineData(false, 38, 11011)]
    [InlineData(false, 96, 11009)]
    [InlineData(true, 38, 11009)]
    public async Task UnavailableMatchWrongTeamOrMissingMapNeverPublishesForeignOwners(bool offline, int mapId, int teamId)
    {
        var handler = new WvwHandler { MatchUnavailable = offline };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var state = await new WvwApiClient(http).LoadMapAsync(mapId, Assigned with { TeamId = teamId }, default);
        Assert.Equal(mapId, state.MapId);
        Assert.False(state.HasLiveOwnership);
        Assert.Empty(state.MatchId);
        Assert.All(state.Objectives, objective => Assert.Equal(CompetitiveTeam.None, objective.Owner));
    }

    [Fact]
    public async Task RefreshesMetadataWithinTenMinutesAndKeepsLastGoodCoordinatesDuringOutage()
    {
        var handler = new WvwHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var clock = new Clock();
        var client = new WvwApiClient(http, clock);
        await client.LoadMapAsync(38, null, default);
        clock.Now = clock.Now.AddMinutes(10);
        handler.CatalogUnavailable = true;
        var stale = await client.LoadMapAsync(38, null, default);
        Assert.Equal(new MapPoint(10606.3, 14580.3), stale.Objectives.Single(x => x.Id == "38-9").Position);
        handler.CatalogUnavailable = false;
        handler.CatalogJson = Catalog.Replace("10606.3,14580.3", "444,555");
        clock.Now = clock.Now.AddSeconds(30);
        var fresh = await client.LoadMapAsync(38, null, default);
        Assert.Equal(new MapPoint(444, 555), fresh.Objectives.Single(x => x.Id == "38-9").Position);
        Assert.Equal(3, handler.CatalogCalls);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class WvwHandler : HttpMessageHandler
    {
        public string CatalogJson { get; set; } = Catalog;
        public string OverviewJson { get; init; } = "[]";
        public string MatchJson { get; init; } = Match;
        public int CatalogCalls { get; private set; }
        public int MatchCalls { get; private set; }
        public bool CatalogUnavailable { get; set; }
        public bool MatchUnavailable { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Null(request.Headers.Authorization);
            var path = request.RequestUri!.PathAndQuery;
            if (path == "/v2/wvw/matches/overview?ids=all")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OverviewJson) });
            bool isCatalog = path == "/v2/wvw/objectives?ids=all&lang=en";
            if (isCatalog) CatalogCalls++;
            else
            {
                Assert.Contains(path, new[]{"/v2/wvw/matches?world=11009", "/v2/wvw/matches?world=11011", "/v2/wvw/matches?world=11001"});
                MatchCalls++;
            }
            bool failed = isCatalog ? CatalogUnavailable : MatchUnavailable;
            return Task.FromResult(new HttpResponseMessage(failed ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            { Content = new StringContent(isCatalog ? CatalogJson : MatchJson) });
        }
    }
}
