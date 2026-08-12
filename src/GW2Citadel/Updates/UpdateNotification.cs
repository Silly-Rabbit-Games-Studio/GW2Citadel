using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace GW2Citadel.Updates;

public enum UpdateNotificationKind
{
    UpdateDetected,
    Verified,
    WaitingForGameExit,
    CompatibilityPending,
    Installed,
    RolledBack,
    ActionRequired
}

public sealed record UpdateNotification(
    UpdateNotificationKind Kind,
    string Title,
    string Message,
    bool RequiresConfirmation = false,
    string ActionLabel = "")
{
    public const string OfficialArcDpsActionLabel = "Install verified arcDPS update";
    public const string UnknownBuildMessage =
        "GW2 update detected - combat temporarily paused; maps and API remain available.";

    public string Identity => string.Join(
        "\u001f",
        Kind.ToString(),
        Title,
        Message,
        RequiresConfirmation ? "1" : "0",
        ActionLabel);

    public static UpdateNotification ForOfficialArcDps(string version) => new(
        UpdateNotificationKind.Verified,
        "Verified arcDPS update",
        string.IsNullOrWhiteSpace(version)
            ? "A verified official arcDPS update is ready. Review and confirm installation."
            : $"Official arcDPS {version} is verified and ready. Review and confirm installation.",
        RequiresConfirmation: true,
        ActionLabel: OfficialArcDpsActionLabel);

    public static UpdateNotification ForCompatibility(CompatibilityDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return decision.CanRunCombat
            ? new(
                UpdateNotificationKind.Verified,
                "Combat compatibility verified",
                "GW2, official arcDPS, and the GW2Citadel extension passed compatibility checks.")
            : new(
                UpdateNotificationKind.CompatibilityPending,
                "Compatibility pending",
                UnknownBuildMessage);
    }

    public static UpdateNotification ForUpdateDetected(string message) => new(
        UpdateNotificationKind.UpdateDetected,
        "Update detected",
        message);

    public static UpdateNotification ForWaitingForGameExit() => new(
        UpdateNotificationKind.WaitingForGameExit,
        "Waiting for game exit",
        "The verified update will install after Guild Wars 2 and GW2Citadel close.");

    public static UpdateNotification ForInstalled() => new(
        UpdateNotificationKind.Installed,
        "Update installed",
        "The verified update was installed successfully.");

    public static UpdateNotification ForRolledBack() => new(
        UpdateNotificationKind.RolledBack,
        "Update rolled back",
        "The previous verified installation was restored after an update could not complete.");

    public static UpdateNotification ForActionRequired(string message) => new(
        UpdateNotificationKind.ActionRequired,
        "Action required",
        message);
}

public static class UpdateNotificationTransition
{
    public static bool ShouldToast(
        UpdateNotification? previous,
        UpdateNotification current,
        bool hasUnacknowledgedResult = false) =>
        (previous is not null &&
            !string.Equals(previous.Identity, current.Identity, StringComparison.Ordinal)) ||
        (previous is null && hasUnacknowledgedResult);
}

public sealed record OfficialArcDpsProof(string Path, string Sha256, string Nonce);

public sealed class OfficialArcDpsConfirmation
{
    private const string ArcDpsProviderName = "arcDPS";
    private readonly string _pendingPlanPath;
    private readonly string _confirmationPath;

    public OfficialArcDpsConfirmation(string pendingPlanPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pendingPlanPath);
        _pendingPlanPath = Path.GetFullPath(pendingPlanPath);
        _confirmationPath = _pendingPlanPath + ".official-arcdps-confirmation.json";
    }

    public bool RequiresAuthorization
    {
        get
        {
            if (!File.Exists(_pendingPlanPath))
                return false;
            try
            {
                using JsonDocument plan = JsonDocument.Parse(File.ReadAllBytes(_pendingPlanPath));
                if (!plan.RootElement.TryGetProperty("providerEntries", out JsonElement providers) ||
                    providers.ValueKind != JsonValueKind.Array)
                    return true;
                foreach (JsonElement provider in providers.EnumerateArray())
                {
                    if (provider.ValueKind == JsonValueKind.Object &&
                        provider.TryGetProperty("name", out JsonElement name) &&
                        name.ValueKind == JsonValueKind.String &&
                        string.Equals(name.GetString(), ArcDpsProviderName, StringComparison.Ordinal))
                        return true;
                }
                return false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                return true;
            }
        }
    }

    public bool CanInstallPendingUpdate => !RequiresAuthorization || IsAuthorized();

    public OfficialArcDpsProof Authorize()
    {
        if (!RequiresAuthorization)
            throw new InvalidOperationException("The pending update does not contain an official arcDPS replacement.");

        string planSha256 = GetPendingPlanSha256();
        string? directory = Path.GetDirectoryName(_confirmationPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("The arcDPS confirmation requires a private updater directory.");
        Directory.CreateDirectory(directory);
        if (TryGetProof(out OfficialArcDpsProof? prior) && File.Exists(prior!.Path))
            File.Delete(prior.Path);

        string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string proofRoot = Path.Combine(directory, "official-arcdps-consents");
        Directory.CreateDirectory(proofRoot);
        string proofPath = Path.Combine(proofRoot, nonce + ".json");
        WriteJsonDurably(
            proofPath,
            new ConfirmationDocument(2, planSha256, nonce, DateTimeOffset.UtcNow));
        var proof = new OfficialArcDpsProof(
            proofPath,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(proofPath))),
            nonce);
        try
        {
            WriteJsonDurably(_confirmationPath, proof);
            return proof;
        }
        catch
        {
            if (File.Exists(proofPath))
                File.Delete(proofPath);
            throw;
        }
    }

    public bool TryGetProof(out OfficialArcDpsProof? proof)
    {
        proof = null;
        if (!RequiresAuthorization || !File.Exists(_confirmationPath))
            return false;
        try
        {
            OfficialArcDpsProof? candidate = JsonSerializer.Deserialize<OfficialArcDpsProof>(
                File.ReadAllBytes(_confirmationPath),
                JsonOptions);
            if (candidate is null ||
                !File.Exists(candidate.Path) ||
                candidate.Nonce.Length != 64 ||
                candidate.Sha256.Length != 64 ||
                !string.Equals(
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(candidate.Path))),
                    candidate.Sha256,
                    StringComparison.Ordinal))
                return false;
            ConfirmationDocument? confirmation = JsonSerializer.Deserialize<ConfirmationDocument>(
                File.ReadAllBytes(candidate.Path),
                JsonOptions);
            if (confirmation is not { SchemaVersion: 2 } ||
                !string.Equals(confirmation.Nonce, candidate.Nonce, StringComparison.Ordinal) ||
                !string.Equals(confirmation.PendingPlanSha256, GetPendingPlanSha256(), StringComparison.Ordinal))
                return false;
            proof = candidate;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public bool IsAuthorized() => TryGetProof(out _);

    private string GetPendingPlanSha256() =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_pendingPlanPath)));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static void WriteJsonDurably<T>(string path, T value)
    {
        string directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("A durable confirmation needs a parent directory.");
        Directory.CreateDirectory(directory);
        string incoming = Path.Combine(directory, ".consent-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(
                incoming, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, value, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(incoming, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(incoming))
                File.Delete(incoming);
        }
    }

    private sealed record ConfirmationDocument(
        int SchemaVersion,
        string PendingPlanSha256,
        string Nonce,
        DateTimeOffset ConfirmedAt);
}

public interface IOfficialArcDpsProofInstallerLauncher : IPendingInstallerLauncher
{
    void Launch(OfficialArcDpsProof proof);
}

public sealed class ConfirmationGatedPendingInstallerLauncher : IPendingInstallerLauncher
{
    private readonly IPendingInstallerLauncher _inner;
    private readonly OfficialArcDpsConfirmation _confirmation;

    public ConfirmationGatedPendingInstallerLauncher(
        IPendingInstallerLauncher inner,
        OfficialArcDpsConfirmation confirmation)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _confirmation = confirmation ?? throw new ArgumentNullException(nameof(confirmation));
    }

    public void Launch()
    {
        if (!_confirmation.RequiresAuthorization)
            _inner.Launch();
        else if (_inner is IOfficialArcDpsProofInstallerLauncher proofLauncher &&
            _confirmation.TryGetProof(out OfficialArcDpsProof? proof))
            proofLauncher.Launch(proof!);
    }
}

public sealed class UpdateNotificationMonitor
{
    private readonly string _updaterRoot;
    private readonly string _pendingPlanPath;
    private readonly Func<CompatibilityDecision> _compatibility;
    private readonly Func<bool> _isGameRunning;
    private string? _currentResultId;

    public UpdateNotificationMonitor(
        string updaterRoot,
        Func<CompatibilityDecision> compatibility,
        Func<bool>? isGameRunning = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(updaterRoot);
        _updaterRoot = Path.GetFullPath(updaterRoot);
        _pendingPlanPath = Path.Combine(_updaterRoot, "pending-update.json");
        _compatibility = compatibility ?? throw new ArgumentNullException(nameof(compatibility));
        _isGameRunning = isGameRunning ?? (() => false);
    }

    public static UpdateNotificationMonitor CreateDefault(
        Func<CompatibilityDecision> compatibility,
        Func<bool>? isGameRunning = null)
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new InvalidOperationException("A private local application-data directory is required for update status.");
        return new UpdateNotificationMonitor(
            Path.Combine(localData, "GW2Citadel", "Updater"),
            compatibility,
            isGameRunning);
    }

    public OfficialArcDpsConfirmation OfficialArcDpsConfirmation => new(_pendingPlanPath);

    public bool HasUnacknowledgedResult => !string.IsNullOrWhiteSpace(_currentResultId);

    public UpdateNotification Current
    {
        get
        {
            try
            {
                UpdateNotification? durableResult = ReadLastUpdateResult();
                if (durableResult is not null)
                    return durableResult;

                UpdateNotification compatibility = UpdateNotification.ForCompatibility(_compatibility());
                if (compatibility.Kind == UpdateNotificationKind.CompatibilityPending)
                    return compatibility;

                UpdateNotification? rollback = ReadRollbackState();
                if (rollback is not null)
                    return rollback;

                ArcObservation? arc = ReadArcObservation();
                if (File.Exists(_pendingPlanPath))
                {
                    OfficialArcDpsConfirmation confirmation = OfficialArcDpsConfirmation;
                    if (confirmation.RequiresAuthorization && !confirmation.IsAuthorized())
                        return UpdateNotification.ForOfficialArcDps(ReadPendingArcVersion() ?? arc?.Version ?? string.Empty);
                    return _isGameRunning()
                        ? UpdateNotification.ForWaitingForGameExit()
                        : new(
                            UpdateNotificationKind.Verified,
                            "Verified update ready",
                            "A signed GW2Citadel update is ready and will install after the app closes.");
                }

                if (arc?.Status == "Installed")
                    return UpdateNotification.ForInstalled();
                if (arc?.Status == "Compatibility Pending")
                    return UpdateNotification.ForUpdateDetected(
                        "An official arcDPS update was detected and is awaiting compatible signed evidence.");

                return compatibility;
            }
            catch (Exception error) when (
                error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                return UpdateNotification.ForActionRequired(
                    "Update state could not be verified. Combat remains paused; maps and API remain available.");
            }
        }
    }

    public void AcknowledgeCurrentResult()
    {
        if (string.IsNullOrWhiteSpace(_currentResultId))
            return;
        string path = Path.Combine(_updaterRoot, "last-update-result.json");
        if (!File.Exists(path))
            return;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("id", out JsonElement id) || id.GetString() != _currentResultId)
            return;
        var acknowledged = new
        {
            schemaVersion = 1,
            id = _currentResultId,
            kind = root.GetProperty("kind").GetString(),
            title = root.GetProperty("title").GetString(),
            message = root.GetProperty("message").GetString(),
            occurredUtc = root.GetProperty("occurredUtc").GetString(),
            acknowledged = true
        };
        WriteJsonDurably(path, acknowledged);
        _currentResultId = null;
    }

    private UpdateNotification? ReadLastUpdateResult()
    {
        _currentResultId = null;
        string path = Path.Combine(_updaterRoot, "last-update-result.json");
        if (!File.Exists(path))
            return null;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
            root.GetProperty("acknowledged").GetBoolean())
            return null;
        string id = root.GetProperty("id").GetString() ?? throw new InvalidDataException("Update result ID is missing.");
        string kindText = root.GetProperty("kind").GetString() ?? throw new InvalidDataException("Update result kind is missing.");
        if (!Enum.TryParse(kindText, ignoreCase: false, out UpdateNotificationKind kind) ||
            kind is not (UpdateNotificationKind.Installed or UpdateNotificationKind.RolledBack or UpdateNotificationKind.ActionRequired))
            throw new InvalidDataException("Update result kind is invalid.");
        _currentResultId = id;
        return new UpdateNotification(
            kind,
            root.GetProperty("title").GetString() ?? string.Empty,
            root.GetProperty("message").GetString() ?? string.Empty);
    }

    private static void WriteJsonDurably<T>(string path, T value)
    {
        string directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("A durable update result needs a parent directory.");
        string incoming = Path.Combine(directory, ".result-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(
                incoming, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(flushToDisk: true);
            }
            File.Move(incoming, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(incoming))
                File.Delete(incoming);
        }
    }

    private UpdateNotification? ReadRollbackState()
    {
        string activeJournal = Path.Combine(_updaterRoot, "backups", "active-transaction.json");
        if (!File.Exists(activeJournal))
            return null;
        using JsonDocument journal = JsonDocument.Parse(File.ReadAllBytes(activeJournal));
        return journal.RootElement.TryGetProperty("Status", out JsonElement status) &&
            status.ValueKind == JsonValueKind.String && status.GetString() == "Recovered"
                ? UpdateNotification.ForRolledBack()
                : null;
    }

    private ArcObservation? ReadArcObservation()
    {
        string path = Path.Combine(_updaterRoot, "arc-observation-state.json");
        if (!File.Exists(path))
            return null;
        return JsonSerializer.Deserialize<ArcObservation>(
            File.ReadAllBytes(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    private string? ReadPendingArcVersion()
    {
        using JsonDocument plan = JsonDocument.Parse(File.ReadAllBytes(_pendingPlanPath));
        if (!plan.RootElement.TryGetProperty("arcObservation", out JsonElement observation) ||
            observation.ValueKind != JsonValueKind.Object ||
            !observation.TryGetProperty("version", out JsonElement version) ||
            version.ValueKind != JsonValueKind.String)
            return null;
        return version.GetString();
    }

    private sealed record ArcObservation(string Version, string Status);
}
