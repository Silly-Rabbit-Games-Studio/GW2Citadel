using System.Net;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwSectorGeometryClientTests
{
    [Fact]
    public void KeepsArenaNetRegionIdFromMapMetadataForTheFloorRequest()
    {
        var result = Gw2MapMetadataClient.Parse("""
            {"id":1652,"region_id":7,"continent_id":2,"name":" Seared Borderlands","type":"RedHome","default_floor":3,
            "map_rect":[[-30720,-43008],[30720,43008]],"continent_rect":[[9214,8958],[11774,12542]]}
            """);
        Assert.NotNull(result);
        Assert.Equal(7, result.RegionId);
    }

    [Fact]
    public async Task UsesTheExactFloorRegionAndMapAndReusesPreviouslyLoadedRings()
    {
        var requests = new List<string>();
        var client = Client(path =>
        {
            requests.Add(path);
            return path switch
            {
                "/v2/continents/2/floors/3/regions/7/maps/1652?lang=en" => Response(1652),
                "/v2/continents/2/floors/3/regions/7/maps/1654?lang=en" => Response(1654),
                _ => throw new InvalidOperationException(path)
            };
        });
        var red = await client.LoadAsync(Map(1652), default);
        var blue = await client.LoadAsync(Map(1654), default);
        Assert.NotNull(red);
        Assert.NotNull(blue);
        Assert.Equal(1652, red.MapId);
        Assert.Equal(1654, blue.MapId);
        Assert.Same(red, await client.LoadAsync(Map(1652), default));
        Assert.Equal(2, requests.Count);
        var sector = Assert.Single(red.Sectors);
        Assert.Equal("Osprey's Palace", sector.Name);
        Assert.Equal(3, sector.Ring.Count);
        Assert.Equal(new MapPoint(10866.9, 11108.4), sector.Ring[0]);
    }

    [Theory]
    [InlineData("{\"id\":1651,\"sectors\":{}}")]
    [InlineData("{\"id\":1652,\"sectors\":{}}")]
    [InlineData("{\"id\":1652,\"sectors\":{\"1\":{\"id\":1,\"bounds\":[]}}}")]
    [InlineData("{\"id\":1652,\"sectors\":{\"1\":{\"id\":1,\"bounds\":[[0,0],[1,1],[2,2]]}}}")]
    [InlineData("{\"id\":1652,\"sectors\":{\"1\":{\"id\":1,\"bounds\":[[0,0],[1,4],[2,\"bad\"]]}}}")]
    public void InvalidOrEmptyGeometryNeverProducesMapArtwork(string response)
    {
        Assert.Null(WvwSectorGeometryClient.Parse(Map(1652), response));
        Assert.Null(WvwSectorGeometryClient.Parse(Map(1652), Response(1651)));
    }

    [Fact]
    public async Task MissingDataAndHttpErrorsYieldNoGeometryAndAreNotRetriedPerFrame()
    {
        int count = 0;
        var client = Client(_ => { count++; throw new HttpRequestException(); });
        Assert.Null(await client.LoadAsync(Map(1652) with { RegionId = 0 }, default));
        Assert.Equal(0, count);
        Assert.Null(await client.LoadAsync(Map(1652), default));
        Assert.Null(await client.LoadAsync(Map(1652), default));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task SwitchingMapsDoesNotWaitForASlowPreviousMapAndCancellationCanRetry()
    {
        var handler = new DelayedRedMap();
        var client = new WvwSectorGeometryClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.guildwars2.com/") });
        using var cancellation = new CancellationTokenSource();
        var red = client.LoadAsync(Map(1652), cancellation.Token);
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var blue = await client.LoadAsync(Map(1654), default).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1654, blue!.MapId);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => red);
        Assert.Equal(1652, (await client.LoadAsync(Map(1652), default))!.MapId);
    }

    [Fact]
    public async Task RefreshesAfterTenMinutesAndKeepsLastValidRingsThroughTransientErrors()
    {
        var clock = new TestClock();
        int count = 0;
        var client = Client(_ => ++count == 2 ? throw new HttpRequestException() : Response(1652), clock);
        var first = await client.LoadAsync(Map(1652), default);
        Assert.NotNull(first);
        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Same(first, await client.LoadAsync(Map(1652), default));
        Assert.Equal(1, count);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Same(first, await client.LoadAsync(Map(1652), default));
        Assert.Equal(2, count);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.NotSame(first, await client.LoadAsync(Map(1652), default));
        Assert.Equal(3, count);
    }

    private static MapMetadata Map(int id) => new(id, "Seared Borderlands", "RedHome", 3, 2, default, default) { RegionId = 7 };

    private static string Response(int id) =>
        """{"id":MAPID,"sectors":{"2142":{"id":2142,"name":" Osprey's Palace","bounds":[[10866.9,11108.4],[10725.3,11083.1],[10731.8,10879],[10866.9,11108.4]]}}}"""
            .Replace("MAPID", id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static WvwSectorGeometryClient Client(Func<string, string> reply, TimeProvider? clock = null) =>
        new(new HttpClient(new Handler(reply)) { BaseAddress = new Uri("https://api.guildwars2.com/") }, clock);

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }

    private sealed class Handler(Func<string, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply(request.RequestUri!.PathAndQuery)) });
    }

    private sealed class DelayedRedMap : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            int id = int.Parse(request.RequestUri!.Segments.Last(), System.Globalization.CultureInfo.InvariantCulture);
            if (id == 1652 && Entered.TrySetResult()) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Response(id)) };
        }
    }
}
