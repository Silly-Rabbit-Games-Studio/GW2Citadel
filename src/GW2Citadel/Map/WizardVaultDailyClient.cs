using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Map;

public sealed record WizardVaultObjective(int Id, string Title, string Track, int Acclaim, int ProgressCurrent, int ProgressComplete, bool Claimed);

public sealed record WizardVaultDaily(int MetaCurrent, int MetaComplete, IReadOnlyList<WizardVaultObjective> Objectives);

public sealed class WizardVaultDailyClient(HttpClient client)
{
    public async Task<WizardVaultDaily> GetAsync(string apiKey, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "v2/account/wizardsvault/daily");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using HttpResponseMessage response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token));
    }

    public static WizardVaultDaily Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        var objectives = new List<WizardVaultObjective>();
        foreach (JsonElement item in root.GetProperty("objectives").EnumerateArray())
        {
            objectives.Add(new WizardVaultObjective(
                item.GetProperty("id").GetInt32(),
                item.GetProperty("title").GetString() ?? "Daily objective",
                item.GetProperty("track").GetString() ?? string.Empty,
                item.GetProperty("acclaim").GetInt32(),
                item.GetProperty("progress_current").GetInt32(),
                item.GetProperty("progress_complete").GetInt32(),
                item.GetProperty("claimed").GetBoolean()));
        }
        return new WizardVaultDaily(
            root.GetProperty("meta_progress_current").GetInt32(),
            root.GetProperty("meta_progress_complete").GetInt32(),
            objectives);
    }
}
