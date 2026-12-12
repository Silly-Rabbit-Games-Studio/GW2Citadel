using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GW2Citadel.Updates;

public sealed class CompatibilityStore
{
    private static readonly HashSet<string> DecisionPropertyNames = new(
        new[]
        {
            "gw2Build", "officialArcDps", "extension", "companionProtocol",
            "mumbleLink", "apiCache", "recognitionData", "reportSchema", "components"
        },
        StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public CompatibilityStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }

    public static CompatibilityStore CreateDefault()
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new InvalidOperationException("A private local application-data directory is required for compatibility state.");
        return new CompatibilityStore(Path.Combine(localData, "GW2Citadel", "Updater", "compatibility.json"));
    }

    public CompatibilityDecision? Load()
    {
        if (!File.Exists(_path))
            return null;

        CompatibilityDecision? decision = JsonSerializer.Deserialize<CompatibilityDecision>(
            File.ReadAllText(_path),
            JsonOptions);
        return IsComplete(decision)
            ? decision
            : throw new InvalidDataException("The stored compatibility decision is incomplete.");
    }

    public CompatibilityDecision LoadOrPending(long observedBuild, DateTimeOffset? checkedAt = null)
    {
        try
        {
            return Load() ?? CompatibilityDecision.ForUnknownBuild(observedBuild, checkedAt);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            return CompatibilityDecision.ForUnknownBuild(observedBuild, checkedAt);
        }
    }

    public void Save(CompatibilityDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (!IsComplete(decision))
            throw new ArgumentException("All eight compatibility decisions are required.", nameof(decision));

        string? directory = Path.GetDirectoryName(_path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("The compatibility store requires a parent directory.");

        Directory.CreateDirectory(directory);
        string incoming = Path.Combine(directory, ".compatibility-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            JsonObject persisted = JsonSerializer.SerializeToNode(decision, JsonOptions)?.AsObject()
                ?? throw new InvalidOperationException("The compatibility decision could not be serialized.");
            if (File.Exists(_path))
            {
                try
                {
                    JsonObject existing = JsonNode.Parse(File.ReadAllText(_path))?.AsObject()
                        ?? throw new JsonException("The existing compatibility state is not an object.");
                    foreach ((string name, JsonNode? value) in existing)
                    {
                        if (!DecisionPropertyNames.Contains(name))
                            persisted[name] = value?.DeepClone();
                    }
                }
                catch (JsonException)
                {
                    // A malformed prior state cannot contribute trusted shared fields.
                }
            }

            using (var stream = new FileStream(
                incoming,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, persisted, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(incoming, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(incoming))
                File.Delete(incoming);
        }
    }

    private static bool IsComplete(CompatibilityDecision? decision)
    {
        if (decision is null || decision.Components.Count != 8)
            return false;

        foreach (ComponentDecision component in decision.Components.Values)
        {
            if (component is null ||
                !Enum.IsDefined(component.State) ||
                string.IsNullOrWhiteSpace(component.Reason) ||
                string.IsNullOrWhiteSpace(component.ObservedVersion) ||
                string.IsNullOrWhiteSpace(component.RequiredVersion) ||
                component.CheckedAt == default ||
                component.CanRun != (component.State == ComponentState.Compatible))
                return false;
        }
        return true;
    }
}
