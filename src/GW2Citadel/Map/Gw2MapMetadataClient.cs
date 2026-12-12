using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Map;

public sealed class Gw2MapMetadataClient
{
    private readonly HttpClient _http;

    public Gw2MapMetadataClient(HttpClient http) => _http = http;

    public async Task<MapMetadata?> GetMapAsync(int mapId, CancellationToken token)
    {
        using var response = await _http.GetAsync($"v2/maps/{mapId}", token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    public static MapMetadata? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var id) || !root.TryGetProperty("map_rect", out var mapRect) ||
            !root.TryGetProperty("continent_rect", out var continentRect))
        {
            return null;
        }

        return new MapMetadata(
            id.GetInt32(),
            root.TryGetProperty("name", out var name) ? name.GetString()?.Trim() ?? $"Map {id.GetInt32()}" : $"Map {id.GetInt32()}",
            root.TryGetProperty("type", out var type) ? type.GetString() ?? "Unknown" : "Unknown",
            root.TryGetProperty("default_floor", out var floor) ? floor.GetInt32() : 1,
            root.TryGetProperty("continent_id", out var continent) ? continent.GetInt32() : 1,
            ReadRectangle(mapRect),
            ReadRectangle(continentRect))
        {
            RegionId = root.TryGetProperty("region_id", out var region) && region.ValueKind == JsonValueKind.Number &&
                region.TryGetInt32(out int regionId) ? regionId : 0
        };
    }

    private static MapRectangle ReadRectangle(JsonElement value)
    {
        var min = value[0];
        var max = value[1];
        return new MapRectangle(
            new MapPoint(min[0].GetDouble(), min[1].GetDouble()),
            new MapPoint(max[0].GetDouble(), max[1].GetDouble()));
    }
}
