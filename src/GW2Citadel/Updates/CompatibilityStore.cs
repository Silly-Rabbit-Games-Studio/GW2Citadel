using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GW2Citadel.Updates;

public sealed class CompatibilityStore
{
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
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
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
            using (var stream = new FileStream(
                incoming,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, decision, JsonOptions);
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
                string.IsNullOrWhiteSpace(component.Reason) ||
                string.IsNullOrWhiteSpace(component.ObservedVersion) ||
                string.IsNullOrWhiteSpace(component.RequiredVersion))
                return false;
        }
        return true;
    }
}
