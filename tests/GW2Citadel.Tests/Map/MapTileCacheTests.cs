using System.Net;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MapTileCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GW2Citadel.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SecondRequestUsesCachedJpeg()
    {
        var handler = new CountingHandler(JpegBytes());
        using var http = new HttpClient(handler);
        var cache = new MapTileCache(http, _root);
        var key = new MapTileKey(1, 1, 4, 7, 9);

        string? first = await cache.GetTilePathAsync(key, CancellationToken.None);
        string? second = await cache.GetTilePathAsync(key, CancellationToken.None);

        Assert.Equal(first, second);
        Assert.True(File.Exists(first));
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("https://tiles.guildwars2.com/1/1/4/7/9.jpg", handler.LastUri?.AbsoluteUri);
    }

    [Fact]
    public async Task ConcurrentRequestsDownloadOnlyOnce()
    {
        var handler = new CountingHandler(JpegBytes(), TimeSpan.FromMilliseconds(30));
        using var http = new HttpClient(handler);
        var cache = new MapTileCache(http, _root);
        var key = new MapTileKey(1, 2, 3, 4, 5);

        string?[] paths = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => cache.GetTilePathAsync(key, CancellationToken.None)));

        Assert.Single(paths.Distinct());
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task NewGameBuildRequestsItsOwnTilesEvenWhenPreviousBuildIsFresh()
    {
        var handler = new CountingHandler(JpegBytes());
        using var http = new HttpClient(handler);
        var cache = new MapTileCache(http, _root);
        var tile = new MapTileKey(2, 3, 5, 15, 12);
        var previous = await cache.GetTilePathAsync(tile, CancellationToken.None, 100);
        var current = await cache.GetTilePathAsync(tile, CancellationToken.None, 101);
        Assert.NotNull(current);
        Assert.NotEqual(previous, current);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task OldTilesAreRefreshed()
    {
        var handler = new CountingHandler(JpegBytes());
        using var http = new HttpClient(handler);
        var cache = new MapTileCache(http, _root);
        var key = new MapTileKey(1, 1, 4, 7, 9);
        string path = (await cache.GetTilePathAsync(key, CancellationToken.None))!;
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-11));

        Assert.Equal(path, await cache.GetTilePathAsync(key, CancellationToken.None));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task InvalidResponseDoesNotLeaveTemporaryOrTileFiles()
    {
        var handler = new CountingHandler([1, 2, 3]);
        using var http = new HttpClient(handler);
        var cache = new MapTileCache(http, _root);

        string? path = await cache.GetTilePathAsync(new MapTileKey(1, 1, 1, 1, 1), CancellationToken.None);

        Assert.Null(path);
        Assert.Empty(Directory.Exists(_root) ? Directory.GetFiles(_root, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public async Task PruneRemovesLeastRecentlyUsedFilesUntilUnderLimit()
    {
        Directory.CreateDirectory(_root);
        string oldFile = Path.Combine(_root, "old.jpg");
        string newFile = Path.Combine(_root, "new.jpg");
        await File.WriteAllBytesAsync(oldFile, new byte[8]);
        await File.WriteAllBytesAsync(newFile, new byte[8]);
        File.SetLastAccessTimeUtc(oldFile, DateTime.UtcNow.AddHours(-2));
        File.SetLastAccessTimeUtc(newFile, DateTime.UtcNow);
        using var http = new HttpClient(new CountingHandler(JpegBytes()));
        var cache = new MapTileCache(http, _root);

        await cache.PruneAsync(8, CancellationToken.None);

        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(newFile));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static byte[] JpegBytes() => [0xFF, 0xD8, 0xFF, 0xD9];

    private sealed class CountingHandler(byte[] response, TimeSpan? delay = null) : HttpMessageHandler
    {
        private int _requestCount;
        public int RequestCount => _requestCount;
        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            LastUri = request.RequestUri;
            if (delay is not null) await Task.Delay(delay.Value, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(response)
            };
        }
    }
}
