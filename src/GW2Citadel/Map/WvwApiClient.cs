using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Map;

public sealed class WvwApiClient
{
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _catalogGate = new(1);
    private IReadOnlyDictionary<string, WvwObjectiveState>? _catalog;
    private DateTimeOffset _catalogRefreshAfter;

    public WvwApiClient(HttpClient client, TimeProvider? clock = null)
    {
        _client = client;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<WvwAccountContext> LoadAccountContextAsync(string apiKey, CancellationToken token)
    {
        using var accountRequest = Authorized("v2/account?v=2024-07-20T01:00:00.000Z", apiKey);
        using HttpResponseMessage accountResponse = await _client.SendAsync(accountRequest, token);
        accountResponse.EnsureSuccessStatusCode();
        string accountJson = await accountResponse.Content.ReadAsStringAsync(token);
        using JsonDocument account = JsonDocument.Parse(accountJson);
        int worldId = account.RootElement.GetProperty("world").GetInt32();
        string worldJson = "{}";
        try
        {
            using HttpResponseMessage worldResponse = await _client.GetAsync($"v2/worlds/{worldId}", token);
            if (worldResponse.IsSuccessStatusCode) worldJson = await worldResponse.Content.ReadAsStringAsync(token);
        }
        catch (Exception error) when (IsDataUnavailable(error, token)) { }
        string wvwJson = "{}";
        using (var wvwRequest = Authorized("v2/account/wvw", apiKey))
        using (HttpResponseMessage wvwResponse = await _client.SendAsync(wvwRequest, token))
        {
            if (wvwResponse.IsSuccessStatusCode)
            {
                wvwJson = await wvwResponse.Content.ReadAsStringAsync(token);
            }
        }
        return ParseAccount(accountJson, worldJson, wvwJson);
    }

    public async Task<IReadOnlyList<WvwMatchChoice>> LoadMatchChoicesAsync(CancellationToken token)
    {
        string json = await _client.GetStringAsync("v2/wvw/matches/overview?ids=all", token);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("The WvW match list must be an array.");
        var choices = new List<WvwMatchChoice>();
        foreach (var match in document.RootElement.EnumerateArray())
        {
            string? id = StringValue(match, "id");
            if (string.IsNullOrWhiteSpace(id) || !match.TryGetProperty("all_worlds", out var worlds) ||
                worlds.ValueKind != JsonValueKind.Object) continue;
            int red = MatchmakingTeam(worlds, "red");
            int blue = MatchmakingTeam(worlds, "blue");
            int green = MatchmakingTeam(worlds, "green");
            if (red > 0 && blue > 0 && green > 0 && red != blue && blue != green && red != green)
                choices.Add(new WvwMatchChoice(id, red, blue, green));
        }
        return choices.OrderBy(choice => choice.MatchId, StringComparer.Ordinal).ToArray();
    }

    // The API interleaves legacy four-digit home worlds and current five-digit WvW teams.
    private static int MatchmakingTeam(JsonElement worlds, string color)
    {
        var candidates = WorldIds(worlds, color).Where(id => id >= 10000).Distinct().ToArray();
        return candidates.Length == 1 ? candidates[0] : 0;
    }

    public Task<CompetitiveMapState> LoadMapAsync(int mapId, WvwAccountContext? account, CancellationToken token) =>
        LoadMapForTeamAsync(mapId, account?.MatchmakingId ?? 0, token);

    public async Task<CompetitiveMapState> LoadMapForTeamAsync(int mapId, int teamId, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mapId);
        var catalog = await GetCatalogAsync(token);
        CompetitiveMapState StaticMap(string status) => new(MapMode.Wvw, "", CompetitiveTeam.None,
            new WvwTeamScores(0, 0, 0),
            catalog?.Values.Where(objective => objective.MapId == mapId).ToArray() ?? [],
            _clock.GetUtcNow(), catalog is null ? "Objective locations unavailable. " + status : status)
        { MapId = mapId };

        if (teamId < 10000)
            return StaticMap("Choose a public WvW team or use an API key with WvW access to see live ownership.");

        try
        {
            string json = await _client.GetStringAsync($"v2/wvw/matches?world={teamId}", token);
            var match = ParseMatch(json);
            var state = WvwMatchResolver.Resolve(teamId, match, _clock.GetUtcNow(), mapId);
            if (state.AssignedTeam == CompetitiveTeam.None) return StaticMap(state.Status);
            if (!state.HasLiveOwnership) return StaticMap("This map is not listed in the current match.");
            var objectives = state.Objectives.Select(live =>
            {
                if (catalog is not null && catalog.TryGetValue(live.Id, out var definition) && definition.MapId == mapId)
                    return live with { Name = definition.Name, Position = definition.Position, IsLabelPosition = definition.IsLabelPosition };
                return live;
            }).ToArray();
            return state with { Objectives = objectives };
        }
        catch (Exception error) when (IsDataUnavailable(error, token))
        {
            return StaticMap("Live WvW match data is unavailable.");
        }
    }

    private static bool IsDataUnavailable(Exception error, CancellationToken token) =>
        error is HttpRequestException or JsonException ||
        (error is OperationCanceledException && !token.IsCancellationRequested);

    private async Task<IReadOnlyDictionary<string, WvwObjectiveState>?> GetCatalogAsync(CancellationToken token)
    {
        await _catalogGate.WaitAsync(token);
        try
        {
            if (_clock.GetUtcNow() >= _catalogRefreshAfter)
            {
                try
                {
                    string json = await _client.GetStringAsync("v2/wvw/objectives?ids=all&lang=en", token);
                    _catalog = ParseObjectiveCatalog(json);
                    _catalogRefreshAfter = _clock.GetUtcNow().AddMinutes(10);
                }
                catch (Exception error) when (IsDataUnavailable(error, token))
                {
                    _catalogRefreshAfter = _clock.GetUtcNow().AddSeconds(30);
                }
            }
            return _catalog;
        }
        finally { _catalogGate.Release(); }
    }

    private static HttpRequestMessage Authorized(string uri, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        return request;
    }

    public static WvwAccountContext ParseAccount(string accountJson, string worldJson, string wvwJson = "{}")
    {
        using JsonDocument account = JsonDocument.Parse(accountJson);
        using JsonDocument world = JsonDocument.Parse(worldJson);
        using JsonDocument accountWvw = JsonDocument.Parse(wvwJson);
        int teamId = 0;
        int rank = 0;
        if (account.RootElement.TryGetProperty("wvw", out JsonElement nestedWvw) && nestedWvw.ValueKind == JsonValueKind.Object)
        {
            if (nestedWvw.TryGetProperty("team_id", out JsonElement nestedTeam) && nestedTeam.ValueKind == JsonValueKind.Number)
                nestedTeam.TryGetInt32(out teamId);
            if (nestedWvw.TryGetProperty("rank", out JsonElement nestedRank) && nestedRank.ValueKind == JsonValueKind.Number)
                nestedRank.TryGetInt32(out rank);
        }
        if (rank == 0 && account.RootElement.TryGetProperty("wvw_rank", out JsonElement legacyRank))
            rank = legacyRank.GetInt32();
        string guildId = "";
        if (accountWvw.RootElement.TryGetProperty("team", out JsonElement team))
            teamId = team.ValueKind == JsonValueKind.Number && team.TryGetInt32(out var currentTeam) ? currentTeam : 0;
        if (accountWvw.RootElement.TryGetProperty("guild", out JsonElement guild) && guild.ValueKind == JsonValueKind.String)
            guildId = guild.GetString() ?? "";
        return new WvwAccountContext(
            account.RootElement.GetProperty("world").GetInt32(),
            world.RootElement.TryGetProperty("name", out var worldName) ? worldName.GetString() ?? "Unknown world" : "Unknown world",
            rank,
            teamId,
            TeamName(teamId),
            guildId);
    }

    public static WvwMatchDocument ParseMatch(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var matchId) ||
            matchId.ValueKind != JsonValueKind.String ||
            (!root.TryGetProperty("all_worlds", out var worlds) && !root.TryGetProperty("worlds", out worlds)) ||
            worlds.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("scores", out var scores) || scores.ValueKind != JsonValueKind.Object)
            throw new JsonException("The WvW match response is incomplete.");
        var matchMaps = new List<WvwMatchMap>();
        if (root.TryGetProperty("maps", out var maps) && maps.ValueKind == JsonValueKind.Array)
        {
            foreach (var map in maps.EnumerateArray())
            {
                if (!TryMapId(map, "id", out int mapId) || !map.TryGetProperty("objectives", out var entries) ||
                    entries.ValueKind != JsonValueKind.Array) continue;
                var objectives = new List<WvwObjectiveState>();
                foreach (var entry in entries.EnumerateArray())
                {
                    string? id = StringValue(entry, "id");
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    DateTimeOffset? flipped = DateTimeOffset.TryParse(StringValue(entry, "last_flipped"),
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
                    objectives.Add(new WvwObjectiveState(id, StringValue(entry, "type") ?? "Objective",
                        ParseTeam(StringValue(entry, "owner")), flipped, StringValue(entry, "claimed_by") ?? "")
                    { MapId = mapId });
                }
                int homeTeamId = StringValue(map, "type") switch
                {
                    "RedHome" => MatchmakingTeam(worlds, "red"),
                    "BlueHome" => MatchmakingTeam(worlds, "blue"),
                    "GreenHome" => MatchmakingTeam(worlds, "green"),
                    _ => 0
                };
                matchMaps.Add(new WvwMatchMap(mapId, objectives) { HomeTeamId = homeTeamId });
            }
        }
        return new WvwMatchDocument(
            matchId.GetString()!,
            new WvwTeamWorlds(WorldIds(worlds, "red"), WorldIds(worlds, "green"), WorldIds(worlds, "blue")),
            new WvwTeamScores(Score(scores, "red"), Score(scores, "green"), Score(scores, "blue")),
            matchMaps);
    }

    private static IReadOnlyDictionary<string, WvwObjectiveState> ParseObjectiveCatalog(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("The WvW objective catalog must be an array.");
        var definitions = new Dictionary<string, WvwObjectiveState>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            string? id = StringValue(entry, "id");
            if (string.IsNullOrWhiteSpace(id) || !TryMapId(entry, "map_id", out int mapId)) continue;
            string type = StringValue(entry, "type") ?? "Objective";
            var labelPosition = ReadPoint(entry, "label_coord");
            var objectivePosition = SearedObjectivePositions.Resolve(mapId, id, type, ReadPoint(entry, "coord"), labelPosition);
            // Some spawns and mercenary camps expose only a map label anchor.
            var visiblePosition = objectivePosition ?? labelPosition;
            definitions[id] = new WvwObjectiveState(id, type, CompetitiveTeam.None)
            {
                MapId = mapId,
                Name = StringValue(entry, "name") ?? id,
                Position = visiblePosition,
                IsLabelPosition = objectivePosition is null && visiblePosition.HasValue
            };
        }
        if (definitions.Count == 0) throw new JsonException("The WvW objective catalog has no map definitions.");
        return definitions;
    }

    private static MapPoint? ReadPoint(JsonElement entry, string propertyName)
    {
        if (entry.TryGetProperty(propertyName, out var coord) && coord.ValueKind == JsonValueKind.Array &&
            coord.GetArrayLength() >= 2 && coord[0].ValueKind == JsonValueKind.Number &&
            coord[1].ValueKind == JsonValueKind.Number && coord[0].TryGetDouble(out double x) &&
            coord[1].TryGetDouble(out double y) && double.IsFinite(x) && double.IsFinite(y))
            return new MapPoint(x, y);
        return null;
    }

    private static bool TryMapId(JsonElement entry, string propertyName, out int mapId)
    {
        mapId = 0;
        return entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(propertyName, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out mapId) && mapId > 0;
    }

    private static string? StringValue(JsonElement entry, string propertyName) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int[] WorldIds(JsonElement worlds, string team)
    {
        if (!worlds.TryGetProperty(team, out JsonElement value)) return [];
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id)) return [id];
        if (value.ValueKind != JsonValueKind.Array) return [];
        return value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _))
            .Select(x => x.GetInt32()).ToArray();
    }
    private static int Score(JsonElement scores, string team) =>
        scores.TryGetProperty(team, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var score) ? score : 0;
    public static CompetitiveTeam ParseTeam(string? value) => value?.ToLowerInvariant() switch
    {
        "red" => CompetitiveTeam.Red,
        "green" => CompetitiveTeam.Green,
        "blue" => CompetitiveTeam.Blue,
        _ => CompetitiveTeam.None
    };

    public static string TeamName(int teamId) => teamId switch
    {
        11001 => "Moogooloo",
        11002 => "Rall's Rest",
        11003 => "Domain of Torment",
        11004 => "Yohlon Haven",
        11005 => "Tombs of Drascir",
        11006 => "Hall of Judgment",
        11007 => "Throne of Balthazar",
        11008 => "Dwayna's Temple",
        11009 => "Abaddon's Prison",
        11010 => "Cathedral of Blood",
        11011 => "Lutgardis Conservatory",
        11012 => "Mosswood",
        12001 => "Skrittsburgh",
        12002 => "Fortune's Vale",
        12003 => "Silent Woods",
        12004 => "Ettin's Back",
        12005 => "Domain of Anguish",
        12006 => "Palawadan",
        12007 => "Bloodstone Gulch",
        12008 => "Frost Citadel",
        12009 => "Dragrimmar",
        12010 => "Grenth's Door",
        12011 => "Mirror of Lyssa",
        12012 => "Melandru's Dome",
        12013 => "Kormir's Library",
        12014 => "Great House Aviary",
        12015 => "Bava Nisos",
        _ => teamId > 0 ? $"WvW Team {teamId}" : ""
    };
}
