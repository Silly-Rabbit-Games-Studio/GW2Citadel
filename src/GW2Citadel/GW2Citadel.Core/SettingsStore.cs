using System;
using System.IO;
using System.Text.Json;
using GW2Citadel.Statistics;

namespace GW2Citadel.Core;

public static class SettingsStore
{
	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	public static CitadelSettings LoadOrCreate()
	{
		return LoadOrCreate(GetSettingsPath());
	}

	public static CitadelSettings LoadOrCreate(string path)
	{
		EnsureSettingsDirectory(path);
		if (File.Exists(path))
		{
			CitadelSettings settings = JsonSerializer.Deserialize<CitadelSettings>(File.ReadAllText(path), JsonOptions) ?? new CitadelSettings();
			return Enum.IsDefined(settings.ColumnDetail)
				? settings
				: settings with { ColumnDetail = ColumnDetailLevel.Essential };
		}
		CitadelSettings citadelSettings = new CitadelSettings();
		Save(citadelSettings, path);
		return citadelSettings;
	}

	public static void Save(CitadelSettings settings)
	{
		Save(settings, GetSettingsPath());
	}

	public static void Save(CitadelSettings settings, string path)
	{
		EnsureSettingsDirectory(path);
		File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
	}

	private static string GetSettingsPath()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel", "settings.json");
	}

	private static void EnsureSettingsDirectory(string path)
	{
		string? directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(directory))
			Directory.CreateDirectory(directory);
	}
}
