using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwTerrainTests
{
    [Theory]
    [InlineData(1651, 5630, 11518, 2560, 3584, "Seared_Borderlands_map.jpg")]
    [InlineData(1652, 9214, 8958, 2560, 3584, "Seared_Borderlands_map.jpg")]
    [InlineData(1654, 12798, 10878, 2560, 3584, "Seared_Borderlands_map.jpg")]
    [InlineData(95, 5630, 11518, 2560, 3584, "nVu2ivF.png")]
    [InlineData(96, 12798, 10878, 2560, 3584, "nVu2ivF.png")]
    [InlineData(1099, 9214, 8958, 3072, 3072, "R5p9fqw.png")]
    [InlineData(968, 5994, 8446, 3072, 3072, "iEpKYL0.jpg")]
    public void SourceUsesConfirmedMapAndGeometry(int id, int x, int y, int width, int height, string image)
    {
        var map = MakeMap(id, x, y, width, height);
        var source = Assert.IsType<WvwTerrainSource>(WvwTerrainSource.ForMap(map));
        Assert.Equal(map.ContinentRect, source.Bounds);
        Assert.EndsWith(image, source.Uri.AbsolutePath);
        Assert.Null(WvwTerrainSource.ForMap(map with { Id = 1699 }));
        Assert.Null(WvwTerrainSource.ForMap(map with { DefaultFloor = 1 }));
        Assert.Null(WvwTerrainSource.ForMap(MakeMap(id, x, y, width + 1, height)));
    }

    [Fact]
    public void EternalBattlegroundsRespectsReplayImageOffset()
    {
        var map = MakeMap(38, 8958, 12798, 3072, 3072);
        var art = Assert.IsType<WvwTerrainSource>(WvwTerrainSource.ForMap(map));
        Assert.Equal(8997.5833333, art.Bounds.Min.X, 5);
        Assert.Equal(12704.25, art.Bounds.Min.Y);
        Assert.Equal(map.ContinentRect.Width, art.Bounds.Width);
        Assert.Equal(map.ContinentRect.Height, art.Bounds.Height);
    }

    [Fact]
    public async Task ReaderDecodesOnlyTheCalibratedImageDimensions()
    {
        var source = WvwTerrainSource.ForMap(MakeMap(96, 12798, 10878, 2560, 3584))!;
        using var stream = new MemoryStream();
        var bmp = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Gray8, null, new byte[] { 40, 80, 90, 250 }, 2);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        png.Save(stream);
        using var http = new HttpClient(new Replay(stream.ToArray()));
        var client = new WvwTerrainClient(http);
        Assert.Null(await client.LoadAsync(source, default));
        var art = await client.LoadAsync(source with { PixelWidth = 2, PixelHeight = 2 }, default);
        Assert.NotNull(art);
        Assert.True(art.Image.IsFrozen);
    }

    [Fact]
    public async Task ReaderRejectsHtmlFromAnImageHost()
    {
        using var http = new HttpClient(new Replay("<html>missing</html>"u8.ToArray()));
        var client = new WvwTerrainClient(http);
        var source = WvwTerrainSource.ForMap(MakeMap(1651, 5630, 11518, 2560, 3584))!;
        Assert.Null(await client.LoadAsync(source, default));
    }

    private static MapMetadata MakeMap(int id, int x, int y, int width, int height) =>
        new(id, "WvW", "BlueHome", 3, 2, default, new(new(x, y), new(x + width, y + height)));

    private sealed class Replay(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }
}
