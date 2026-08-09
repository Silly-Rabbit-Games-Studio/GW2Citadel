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

    public WvwApiClient(HttpClient client) => _client = client;

    public async Task<WvwAccountContext> LoadAccountContextAsync(string apiKey, CancellationToken token)
    {
        using var accountRequest = Authorized("v2/account", apiKey);
        using HttpResponseMessage accountResponse = await _client.SendAsync(accountRequest, token);
        accountResponse.EnsureSuccessStatusCode();
        string accountJson = await accountResponse.Content.ReadAsStringAsync(token);
        using JsonDocument account = JsonDocument.Parse(accountJson);
        int worldId = account.RootElement.GetProperty("world").GetInt32();
        using HttpResponseMessage worldResponse = await _client.GetAsync($"v2/worlds/{worldId}", token);
        worldResponse.EnsureSuccessStatusCode();
        return ParseAccount(accountJson, await worldResponse.Content.ReadAsStringAsync(token));
    }

    public async Task<CompetitiveMapState> LoadMatchAsync(WvwAccountContext account, CancellationToken token)
    {
        using HttpResponseMessage response = await _client.GetAsync($"v2/wvw/matches?world={account.WorldId}", token);
        response.EnsureSuccessStatusCode();
        WvwMatchDocument document = ParseMatch(await response.Content.ReadAsStringAsync(token));
        return WvwMatchResolver.Resolve(account.WorldId, document, DateTimeOffset.UtcNow);
    }

    private static HttpRequestMessage Authorized(string uri, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        return request;
    }

    public static WvwAccountContext ParseAccount(string accountJson, string worldJson)
    {
        using JsonDocument account = JsonDocument.Parse(accountJson);
        using JsonDocument world = JsonDocument.Parse(worldJson);
        int rank = account.RootElement.TryGetProperty("wvw_rank", out JsonElement rankElement)
            ? rankElement.GetInt32() : 0;
        return new WvwAccountContext(
            account.RootElement.GetProperty("world").GetInt32(),
            world.RootElement.GetProperty("name").GetString() ?? "Unknown world",
            rank);
    }

    public static WvwMatchDocument ParseMatch(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        JsonElement worlds = root.TryGetProperty("all_worlds", out JsonElement allWorlds)
            ? allWorlds : root.GetProperty("worlds");
        JsonElement scores = root.GetProperty("scores");
        var objectives = new List<WvwObjectiveState>();
        if (root.TryGetProperty("maps", out JsonElement maps))
        foreach (JsonElement map in maps.EnumerateArray())
        if (map.TryGetProperty("objectives", out JsonElement mapObjectives))
        foreach (JsonElement objective in mapObjectives.EnumerateArray())
        {
            DateTimeOffset? flipped = null;
            if (objective.TryGetProperty("last_flipped", out JsonElement flippedElement) &&
                DateTimeOffset.TryParse(flippedElement.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)) flipped = parsed;
            objectives.Add(new WvwObjectiveState(
                objective.GetProperty("id").GetString() ?? "",
                objective.TryGetProperty("type", out JsonElement type) ? type.GetString() ?? "Objective" : "Objective",
                ParseTeam(objective.TryGetProperty("owner", out JsonElement owner) ? owner.GetString() : null),
                flipped,
                objective.TryGetProperty("claimed_by", out JsonElement guild) ? guild.GetString() ?? "" : ""));
        }
        return new WvwMatchDocument(
            root.GetProperty("id").GetString() ?? "",
            new WvwTeamWorlds(WorldIds(worlds, "red"), WorldIds(worlds, "green"), WorldIds(worlds, "blue")),
            new WvwTeamScores(Score(scores, "red"), Score(scores, "green"), Score(scores, "blue")),
            objectives);
    }

    private static int[] WorldIds(JsonElement worlds, string team) =>
        worlds.TryGetProperty(team, out JsonElement value)
            ? value.EnumerateArray().Select(x => x.GetInt32()).ToArray() : [];
    private static int Score(JsonElement scores, string team) =>
        scores.TryGetProperty(team, out JsonElement value) ? value.GetInt32() : 0;
    public static CompetitiveTeam ParseTeam(string? value) => value?.ToLowerInvariant() switch
    {
        "red" => CompetitiveTeam.Red,
        "green" => CompetitiveTeam.Green,
        "blue" => CompetitiveTeam.Blue,
        _ => CompetitiveTeam.None
    };
}
