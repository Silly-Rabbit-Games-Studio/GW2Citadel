using System.Net;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwRotationTests
{
    [Fact]
    public void VisitingAnotherBorderlandShowsItsHomeTeamEvenWhenFollowingTheBlueTeam()
    {
        const string response = """
            {"id":"1-2","all_worlds":{"red":[1001,11008],"blue":[11001],"green":[11005]},
             "scores":{"red":4,"blue":3,"green":2},"maps":[
             {"id":1652,"type":"RedHome","objectives":[]},{"id":38,"type":"Center","objectives":[]}]}
            """;
        var match = WvwApiClient.ParseMatch(response);
        var home = WvwMatchResolver.Resolve(11001, match, DateTimeOffset.UnixEpoch, 1652);
        Assert.Equal(CompetitiveTeam.Blue, home.AssignedTeam);
        Assert.Equal("Dwayna's Temple", WvwApiClient.TeamName(home.HomeTeamId));
        Assert.Equal(0, WvwMatchResolver.Resolve(11001, match, DateTimeOffset.UnixEpoch, 38).HomeTeamId);
    }

    [Fact]
    public async Task RunningClientFollowsPublicTeamAcrossMatchResetAndRefreshesNewObjectiveLocations()
    {
        const int followedTeam = 11001;
        const int seared = 1654;
        const int desert = 1099;
        var clock = new Clock();
        var api = new RotatingMatch();
        using var http = new HttpClient(api) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var client = new WvwApiClient(http, clock);

        var before = await client.LoadMapForTeamAsync(seared, followedTeam, default);
        Assert.True(before.HasLiveOwnership);
        Assert.Equal(followedTeam, before.FollowedTeamId);
        Assert.Equal("1-2", before.MatchId);
        Assert.Equal(CompetitiveTeam.Blue, before.AssignedTeam);
        var searedKeep = Assert.Single(before.Objectives);
        Assert.Equal(CompetitiveTeam.Blue, searedKeep.Owner);
        Assert.Equal(new MapPoint(100, 200), searedKeep.Position);

        api.AfterReset = true;
        clock.Now = clock.Now.AddSeconds(20);
        var after = await client.LoadMapForTeamAsync(desert, followedTeam, default);
        Assert.True(after.HasLiveOwnership);
        Assert.Equal(followedTeam, after.FollowedTeamId);
        Assert.Equal("1-3", after.MatchId);
        Assert.Equal(CompetitiveTeam.Red, after.AssignedTeam);
        var desertKeep = Assert.Single(after.Objectives);
        Assert.Equal("1099-114", desertKeep.Id);
        Assert.Equal(CompetitiveTeam.Red, desertKeep.Owner);
        Assert.Null(desertKeep.Position);

        var oldMap = await client.LoadMapForTeamAsync(seared, followedTeam, default);
        Assert.False(oldMap.HasLiveOwnership);
        Assert.Empty(oldMap.MatchId);
        Assert.Equal(CompetitiveTeam.None, oldMap.AssignedTeam);
        var oldKeep = Assert.Single(oldMap.Objectives);
        Assert.Equal(searedKeep.Id, oldKeep.Id);
        Assert.Equal(CompetitiveTeam.None, oldKeep.Owner);
        Assert.Equal(1, api.CatalogRequests);

        clock.Now = DateTimeOffset.UnixEpoch.AddMinutes(10);
        var refreshed = await client.LoadMapForTeamAsync(desert, followedTeam, default);
        var located = Assert.Single(refreshed.Objectives);
        Assert.True(refreshed.HasLiveOwnership);
        Assert.Equal("New desert keep", located.Name);
        Assert.Equal(new MapPoint(500, 600), located.Position);
        Assert.Equal(CompetitiveTeam.Red, located.Owner);
        Assert.Equal(2, api.CatalogRequests);
        Assert.Equal(4, api.MatchRequests);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RotatingMatch : HttpMessageHandler
    {
        public bool AfterReset { get; set; }
        public int CatalogRequests { get; private set; }
        public int MatchRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Null(request.Headers.Authorization);
            string json;
            if (request.RequestUri!.PathAndQuery == "/v2/wvw/objectives?ids=all&lang=en")
            {
                CatalogRequests++;
                const string seared = """{"id":"1654-32","map_id":1654,"name":"Seared keep","type":"Keep","coord":[100,200]}""";
                const string desert = """{"id":"1099-114","map_id":1099,"name":"New desert keep","type":"Keep","coord":[500,600]}""";
                json = AfterReset ? $"[{seared},{desert}]" : $"[{seared}]";
            }
            else
            {
                Assert.Equal("/v2/wvw/matches?world=11001", request.RequestUri.PathAndQuery);
                MatchRequests++;
                json = AfterReset
                    ? """{"id":"1-3","all_worlds":{"red":[11001],"blue":[11005],"green":[11008]},"scores":{"red":8,"green":2,"blue":1},"maps":[{"id":1099,"objectives":[{"id":"1099-114","type":"Keep","owner":"Red"}]}]}"""
                    : """{"id":"1-2","all_worlds":{"red":[11008],"blue":[11001],"green":[11005]},"scores":{"red":20,"green":30,"blue":40},"maps":[{"id":1654,"objectives":[{"id":"1654-32","type":"Keep","owner":"Blue"}]}]}""";
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
