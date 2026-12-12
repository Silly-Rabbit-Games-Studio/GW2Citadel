using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Core;

public sealed class Gw2ApiClient : IDisposable
{
	private readonly HttpClient _public = new HttpClient
	{
		BaseAddress = new Uri("https://api.guildwars2.com/")
	};

	public int PublicSpecializationCount { get; private set; }

	public async Task<string> LoadPublicDataAsync(CancellationToken token = default(CancellationToken))
	{
		using HttpResponseMessage response = await _public.GetAsync("v2/specializations", token);
		response.EnsureSuccessStatusCode();
		int[] array = (await response.Content.ReadFromJsonAsync<int[]>(token)) ?? Array.Empty<int>();
		PublicSpecializationCount = array.Length;
		return $"Public GW2 data connected: {array.Length} specializations available.";
	}

	public async Task<string> LoadAccountSummaryAsync(string apiKey, CancellationToken token = default(CancellationToken))
	{
		using HttpClient client = new HttpClient
		{
			BaseAddress = new Uri("https://api.guildwars2.com/")
		};
		client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
		using HttpResponseMessage tokenResponse = await client.GetAsync("v2/tokeninfo", token);
		tokenResponse.EnsureSuccessStatusCode();
		using JsonDocument tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(token));
		JsonElement value;
		string permissions = (tokenJson.RootElement.TryGetProperty("permissions", out value) ? string.Join(", ", from x in value.EnumerateArray()
			select x.GetString()) : "unknown");
		using HttpResponseMessage accountResponse = await client.GetAsync("v2/account", token);
		accountResponse.EnsureSuccessStatusCode();
		using JsonDocument accountJson = JsonDocument.Parse(await accountResponse.Content.ReadAsStringAsync(token));
		string accountName = accountJson.RootElement.GetProperty("name").GetString() ?? "Account";
		using HttpResponseMessage charactersResponse = await client.GetAsync("v2/characters?page=0&page_size=200", token);
		charactersResponse.EnsureSuccessStatusCode();
		using JsonDocument jsonDocument = JsonDocument.Parse(await charactersResponse.Content.ReadAsStringAsync(token));
		string[] array = jsonDocument.RootElement.EnumerateArray().Select(delegate(JsonElement character)
		{
			string? value2 = character.GetProperty("name").GetString();
			string? value3 = character.GetProperty("profession").GetString();
			int @int = character.GetProperty("level").GetInt32();
			JsonElement value5;
			int value4 = (character.TryGetProperty("equipment", out value5) ? value5.GetArrayLength() : 0);
			JsonElement value7;
			int value6 = (character.TryGetProperty("build_tabs", out value7) ? value7.GetArrayLength() : 0);
			Dictionary<string, int> dictionary = new Dictionary<string, int>
			{
				["Power DPS"] = 0,
				["Condition DPS"] = 0,
				["Healing/Support"] = 0,
				["Durability"] = 0
			};
			if (value5.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in value5.EnumerateArray())
				{
					if (item.TryGetProperty("stats", out var value8) && value8.TryGetProperty("attributes", out var value9))
					{
						foreach (JsonProperty item2 in value9.EnumerateObject())
						{
							int value10;
							int num = (item2.Value.TryGetInt32(out value10) ? value10 : 0);
							bool flag;
							switch (item2.Name)
							{
							case "Power":
							case "Precision":
							case "Ferocity":
								flag = true;
								break;
							default:
								flag = false;
								break;
							}
							if (flag)
							{
								dictionary["Power DPS"] += num;
							}
							string name = item2.Name;
							if ((name == "ConditionDamage" || name == "Expertise") ? true : false)
							{
								dictionary["Condition DPS"] += num;
							}
							name = item2.Name;
							if ((name == "Healing" || name == "Concentration") ? true : false)
							{
								dictionary["Healing/Support"] += num;
							}
							name = item2.Name;
							if ((name == "Toughness" || name == "Vitality") ? true : false)
							{
								dictionary["Durability"] += num;
							}
						}
					}
				}
			}
			KeyValuePair<string, int> keyValuePair = dictionary.MaxBy((KeyValuePair<string, int> x) => x.Value);
			string value11 = ((keyValuePair.Value > 0) ? keyValuePair.Key : "Role not available from API equipment data");
			return $"{value2} — Level {@int} {value3}\n  Build: {value11}; {value4} equipment entries; {value6} build tabs";
		}).ToArray();
		return $"{accountName}\nPermissions: {permissions}\nCharacters: {array.Length}\n\n{string.Join("\n", array)}";
	}

	public void Dispose()
	{
		_public.Dispose();
	}
}
