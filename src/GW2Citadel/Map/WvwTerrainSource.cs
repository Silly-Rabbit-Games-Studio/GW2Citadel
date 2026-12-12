using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace GW2Citadel.Map;

internal sealed record WvwTerrainSource(
    int MapId, Uri Uri, MapRectangle Bounds, int PixelWidth, int PixelHeight, string Credit)
{
    // Legacy image bounds and dimensions are paired in the GW2 Elite Insights
    // WvWLogic.GetCombatMapInternal and LogImages catalog. Seared uses the wiki's
    // unannotated native map; separate home maps have different continent origins.
    public static WvwTerrainSource? ForMap(MapMetadata map)
    {
        if (map.ContinentId != 2 || map.DefaultFloor != 3)
            return null;
        var rect = map.ContinentRect;
        bool Matches(double x, double y, double w, double h) =>
            rect.Min == new MapPoint(x, y) && rect.Width == w && rect.Height == h;
        const string wiki = "ArenaNet / Guild Wars 2 Wiki";
        const string replay = "ArenaNet / GW2 Elite Insights";
        const string alpine = "https://i.imgur.com/nVu2ivF.png";
        switch (map.Id)
        {
            case 1651 when Matches(5630, 11518, 2560, 3584):
            case 1652 when Matches(9214, 8958, 2560, 3584):
            case 1654 when Matches(12798, 10878, 2560, 3584):
                return new(map.Id, new Uri("https://wiki.guildwars2.com/images/c/c1/Seared_Borderlands_map.jpg"),
                    rect, 2560, 3584, wiki);
            case 95 when Matches(5630, 11518, 2560, 3584):
            case 96 when Matches(12798, 10878, 2560, 3584):
                return new(map.Id, new Uri(alpine), rect, 697, 1000, replay);
            case 1099 when Matches(9214, 8958, 3072, 3072):
                return new(map.Id, new Uri("https://i.imgur.com/R5p9fqw.png"), rect, 1000, 1000, replay);
            case 968 when Matches(5994, 8446, 3072, 3072):
                return new(map.Id, new Uri("https://i.imgur.com/iEpKYL0.jpg"), rect, 3556, 3646, replay);
            case 38 when Matches(8958, 12798, 3072, 3072):
                // This particular image is centered 950 game inches east and
                // 2250 north of the zone center. One continent unit is 24 inches.
                var min = new MapPoint(rect.Min.X + 950d / 24, rect.Min.Y - 2250d / 24);
                return new(map.Id, new Uri("https://i.imgur.com/t0khtQd.png"),
                    new MapRectangle(min, new(min.X + rect.Width, min.Y + rect.Height)), 954, 1000, replay);
            default:
                return null;
        }
    }
}

internal sealed record WvwTerrainArtwork(WvwTerrainSource Source, BitmapSource Image);

internal sealed class WvwTerrainClient(HttpClient http)
{
    private const int MaxBytes = 16 * 1024 * 1024;

    public async Task<WvwTerrainArtwork?> LoadAsync(WvwTerrainSource source, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source.Uri);
        request.Headers.UserAgent.ParseAdd("GW2Citadel/1.0");
        request.Headers.Accept.ParseAdd("image/png, image/jpeg");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
            return null;
        using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = new MemoryStream();
        byte[] chunk = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (data.Length + count > MaxBytes) return null;
            data.Write(chunk, 0, count);
        }
        token.ThrowIfCancellationRequested();
        if (data.Length < 8) return null;
        var bytes = data.GetBuffer();
        bool png = bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G';
        bool jpeg = bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff;
        if (!png && !jpeg) return null;
        data.Position = 0;
        var decoder = BitmapDecoder.Create(data, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var original = decoder.Frames[0];
        // A remade map or placeholder needs a new calibration.
        if (original.PixelWidth != source.PixelWidth || original.PixelHeight != source.PixelHeight) return null;
        data.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = Math.Min(original.PixelWidth, 1280);
        bitmap.StreamSource = data;
        bitmap.EndInit();
        bitmap.Freeze();
        return new WvwTerrainArtwork(source, bitmap);
    }
}
