using System;
using System.IO;
using System.Text.Json;

namespace GW2Citadel.Core;

public static class SettingsStore
{
	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public static CitadelSettings LoadOrCreate()
	{
		string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel");
		string path = Path.Combine(text, "settings.json");
		Directory.CreateDirectory(text);
		if (File.Exists(path))
		{
			return JsonSerializer.Deserialize<CitadelSettings>(File.ReadAllText(path), JsonOptions) ?? new CitadelSettings();
		}
		CitadelSettings citadelSettings = new CitadelSettings();
		File.WriteAllText(path, JsonSerializer.Serialize(citadelSettings, JsonOptions));
		return citadelSettings;
	}
}
