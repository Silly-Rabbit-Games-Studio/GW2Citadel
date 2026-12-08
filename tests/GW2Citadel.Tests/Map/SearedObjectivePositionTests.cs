using System.Net;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class SearedObjectivePositionTests
{
    [Theory]
    [InlineData(1651, 6888.59, 13070.9, 6867.84, 12739.9, 6907, 12670)]
    [InlineData(1652, 10472.6, 10510.9, 10451.8, 10179.9, 10491, 10110)]
    [InlineData(1654, 14056.6, 12430.9, 14035.8, 12099.9, 14075, 12030)]
    public void ThreeBorderlandGarrisonsUseTheirOwnContinentOrigins(int mapId,
        double oldX, double oldY, double labelX, double labelY, double newX, double newY)
    {
        var position = SearedObjectivePositions.Resolve(mapId, $"{mapId}-37", "Keep", new MapPoint(oldX, oldY), new MapPoint(labelX, labelY));
        Assert.Equal(new MapPoint(newX, newY), position);
    }

    [Fact]
    public void UpdatedOfficialCoordinatesLabelsAndUnrelatedMapsPassThrough()
    {
        var position = new MapPoint(14056.6, 12430.9);
        var label = new MapPoint(14035.8, 12099.9);
        var updated = new MapPoint(14062, 12027);
        Assert.Equal(updated, SearedObjectivePositions.Resolve(1654, "1654-37", "Keep", updated, label));
        Assert.Equal(position, SearedObjectivePositions.Resolve(1654, "1654-37", "Keep", position, updated));
        Assert.Equal(position, SearedObjectivePositions.Resolve(1654, "1654-37", "Camp", position, label));
        Assert.Equal(position, SearedObjectivePositions.Resolve(38, "38-37", "Keep", position, label));
        Assert.Equal(position, SearedObjectivePositions.Resolve(1654, "1651-37", "Keep", position, label));
        Assert.Null(SearedObjectivePositions.Resolve(1654, "1654-37", "Keep", null, label));
    }

    [Fact]
    public async Task LiveOwnersAndNamesSurviveEastAndWestKeepPositionCorrection()
    {
        using var http = new HttpClient(new BlueBorderland()) { BaseAddress = new Uri("https://api.guildwars2.com/") };
        var result = await new WvwApiClient(http).LoadMapForTeamAsync(1654, 11001, default);
        Assert.True(result.HasLiveOwnership);
        var east = Assert.Single(result.Objectives, o => o.Id == "1654-32");
        var west = Assert.Single(result.Objectives, o => o.Id == "1654-33");
        Assert.Equal(new MapPoint(14875, 12740), east.Position);
        Assert.Equal(new MapPoint(13118, 12676), west.Position);
        Assert.Equal("Askalion Hills", east.Name);
        Assert.Equal("Ascension Bay", west.Name);
        Assert.Equal(CompetitiveTeam.Blue, east.Owner);
        Assert.Equal(CompetitiveTeam.Red, west.Owner);
    }

    private sealed class BlueBorderland : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string data = request.RequestUri!.AbsolutePath switch
            {
                "/v2/wvw/objectives" => """
                    [{"id":"1654-32","map_id":1654,"type":"Keep","name":"Askalion Hills","coord":[15252.2,12880.7],"label_coord":[14825.9,12849.1]},
                     {"id":"1654-33","map_id":1654,"type":"Keep","name":"Ascension Bay","coord":[13035.1,12956.6],"label_coord":[13309.3,12733.2]}]
                    """,
                "/v2/wvw/matches" => """
                    {"id":"1-2","all_worlds":{"red":[11002],"blue":[11001],"green":[11003]},"scores":{"red":3,"blue":4,"green":5},
                     "maps":[{"id":1654,"objectives":[{"id":"1654-32","type":"Keep","owner":"Blue"},{"id":"1654-33","type":"Keep","owner":"Red"}]}]}
                    """,
                _ => throw new InvalidOperationException("Unexpected endpoint.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(data) });
        }
    }
}
