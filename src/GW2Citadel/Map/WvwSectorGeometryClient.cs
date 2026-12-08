using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Map;

public sealed record WvwSector(int Id, string Name, IReadOnlyList<MapPoint> Ring);

public sealed record WvwSectorMap(int MapId, int Floor, int RegionId, int ContinentId, IReadOnlyList<WvwSector> Sectors);

public sealed class WvwSectorGeometryClient
{
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<(int Continent, int Floor, int Region, int Map), CacheEntry> _entries = new();

    public WvwSectorGeometryClient(HttpClient http, TimeProvider? clock = null)
    {
        _http = http;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<WvwSectorMap?> LoadAsync(MapMetadata map, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (MapModeClassifier.Classify(map) != MapMode.Wvw || map.RegionId <= 0 || map.ContinentId <= 0 || map.Id <= 0)
            return null;

        var entry = _entries.GetOrAdd((map.ContinentId, map.DefaultFloor, map.RegionId, map.Id), _ => new CacheEntry());
        await entry.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_clock.GetUtcNow() < entry.RefreshAfter)
                return entry.Geometry;
            string url = $"v2/continents/{map.ContinentId}/floors/{map.DefaultFloor}/regions/{map.RegionId}/maps/{map.Id}?lang=en";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(6));
            var retryIn = TimeSpan.FromSeconds(30);
            try
            {
                string json = await _http.GetStringAsync(url, deadline.Token).ConfigureAwait(false);
                entry.Geometry = Parse(map, json);
                if (entry.Geometry is not null) retryIn = TimeSpan.FromMinutes(10);
            }
            catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                entry.Geometry = null;
            }
            catch (HttpRequestException) { }
            catch (JsonException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            entry.RefreshAfter = _clock.GetUtcNow().Add(retryIn);
            return entry.Geometry;
        }
        finally { entry.Gate.Release(); }
    }

    public static WvwSectorMap? Parse(MapMetadata map, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !TryId(root, out int id) || id != map.Id ||
            !root.TryGetProperty("sectors", out var sectors) || sectors.ValueKind != JsonValueKind.Object)
            return null;

        var result = new List<WvwSector>();
        foreach (var property in sectors.EnumerateObject())
        {
            var sector = property.Value;
            if (sector.ValueKind != JsonValueKind.Object || !TryId(sector, out int sectorId) ||
                !sector.TryGetProperty("bounds", out var bounds) || bounds.ValueKind != JsonValueKind.Array)
                continue;
            var ring = ReadRing(bounds);
            if (ring is null) continue;
            string name = sector.TryGetProperty("name", out var label) && label.ValueKind == JsonValueKind.String
                ? label.GetString()!.Trim() : "";
            result.Add(new WvwSector(sectorId, name, ring));
        }
        return result.Count > 0 ? new WvwSectorMap(map.Id, map.DefaultFloor, map.RegionId, map.ContinentId, result) : null;
    }

    private static bool TryId(JsonElement value, out int id)
    {
        id = 0;
        return value.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number &&
            number.TryGetInt32(out id) && id > 0;
    }

    private static List<MapPoint>? ReadRing(JsonElement bounds)
    {
        var ring = new List<MapPoint>();
        foreach (var vertex in bounds.EnumerateArray())
        {
            if (vertex.ValueKind != JsonValueKind.Array || vertex.GetArrayLength() != 2 ||
                vertex[0].ValueKind != JsonValueKind.Number || vertex[1].ValueKind != JsonValueKind.Number ||
                !vertex[0].TryGetDouble(out double x) || !vertex[1].TryGetDouble(out double y) ||
                !double.IsFinite(x) || !double.IsFinite(y))
                return null;
            var point = new MapPoint(x, y);
            if (ring.Count == 0 || ring[^1] != point) ring.Add(point);
        }
        if (ring.Count > 1 && ring[^1] == ring[0]) ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3) return null;
        double twiceArea = 0;
        var previous = ring[^1];
        foreach (var point in ring)
        {
            twiceArea += previous.X * point.Y - previous.Y * point.X;
            previous = point;
        }
        return twiceArea != 0 && double.IsFinite(twiceArea) ? ring : null;
    }

    private sealed class CacheEntry
    {
        public SemaphoreSlim Gate { get; } = new(1);
        public DateTimeOffset RefreshAfter { get; set; }
        public WvwSectorMap? Geometry { get; set; }
    }
}
