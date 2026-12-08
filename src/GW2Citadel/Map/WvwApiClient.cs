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
        using var accountRequest = Authorized("v2/account?v=2024-07-20T01:00:00.000Z", apiKey);
        using HttpResponseMessage accountResponse = await _client.SendAsync(accountRequest, token);
        accountResponse.EnsureSuccessStatusCode();
        string accountJson = await accountResponse.Content.ReadAsStringAsync(token);
        using JsonDocument account = JsonDocument.Parse(accountJson);
        int worldId = account.RootElement.GetProperty("world").GetInt32();
        using HttpResponseMessage worldResponse = await _client.GetAsync($"v2/worlds/{worldId}", token);
        worldResponse.EnsureSuccessStatusCode();
        string wvwJson = "{}";
        using (var wvwRequest = Authorized("v2/account/wvw", apiKey))
        using (HttpResponseMessage wvwResponse = await _client.SendAsync(wvwRequest, token))
        {
            if (wvwResponse.IsSuccessStatusCode)
            {
                wvwJson = await wvwResponse.Content.ReadAsStringAsync(token);
            }
        }
        return ParseAccount(accountJson, await worldResponse.Content.ReadAsStringAsync(token), wvwJson);
    }

    public async Task<CompetitiveMapState> LoadMatchAsync(WvwAccountContext account, CancellationToken token)
    {
        using HttpResponseMessage response = await _client.GetAsync($"v2/wvw/matches?world={account.MatchmakingId}", token);
        response.EnsureSuccessStatusCode();
        WvwMatchDocument document = ParseMatch(await response.Content.ReadAsStringAsync(token));
        return WvwMatchResolver.Resolve(account.MatchmakingId, document, DateTimeOffset.UtcNow);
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
        if (account.RootElement.TryGetProperty("wvw", out JsonElement nestedWvw))
        {
            if (nestedWvw.TryGetProperty("team_id", out JsonElement nestedTeam)) teamId = nestedTeam.GetInt32();
            if (nestedWvw.TryGetProperty("rank", out JsonElement nestedRank)) rank = nestedRank.GetInt32();
        }
        if (rank == 0 && account.RootElement.TryGetProperty("wvw_rank", out JsonElement legacyRank))
            rank = legacyRank.GetInt32();
        string guildId = "";
        if (accountWvw.RootElement.TryGetProperty("team", out JsonElement team)) teamId = team.GetInt32();
        if (accountWvw.RootElement.TryGetProperty("guild", out JsonElement guild) && guild.ValueKind == JsonValueKind.String)
            guildId = guild.GetString() ?? "";
        return new WvwAccountContext(
            account.RootElement.GetProperty("world").GetInt32(),
            world.RootElement.GetProperty("name").GetString() ?? "Unknown world",
            rank,
            teamId,
            TeamName(teamId),
            guildId);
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

    private static int[] WorldIds(JsonElement worlds, string team)
    {
        if (!worlds.TryGetProperty(team, out JsonElement value)) return [];
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id)) return [id];
        if (value.ValueKind != JsonValueKind.Array) return [];
        return value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _))
            .Select(x => x.GetInt32()).ToArray();
    }
    private static int Score(JsonElement scores, string team) =>
        scores.TryGetProperty(team, out JsonElement value) ? value.GetInt32() : 0;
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
        _ => teamId > 0 ? $"WvW Team {teamId}" : ""
    };
}
