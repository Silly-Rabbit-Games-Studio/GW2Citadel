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
    public const string CombatReadyTitle = "Combat compatibility verified";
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
                CombatReadyTitle,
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

public sealed record LiveArcDpsAuthorization(string PlanSha256, string Nonce, string Challenge);

public sealed class OfficialArcDpsConfirmation
{
    private const string ArcDpsProviderName = "arcDPS";
    private readonly string _pendingPlanPath;
    private readonly object _sync = new();
    private PendingAuthorization? _authorization;

    public OfficialArcDpsConfirmation(string pendingPlanPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pendingPlanPath);
        _pendingPlanPath = Path.GetFullPath(pendingPlanPath);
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

    public void Authorize()
    {
        if (!RequiresAuthorization)
            throw new InvalidOperationException("The pending update does not contain an official arcDPS replacement.");
        lock (_sync)
            _authorization = new PendingAuthorization(
                GetPendingPlanSha256(),
                Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    public bool TryConsumeForHandshake(
        string planSha256,
        string challenge,
        out LiveArcDpsAuthorization? authorization)
    {
        authorization = null;
        PendingAuthorization? pending;
        lock (_sync)
        {
            pending = _authorization;
            _authorization = null;
        }
        if (pending is null || string.IsNullOrWhiteSpace(challenge))
            return false;
        try
        {
            string currentPlanSha256 = GetPendingPlanSha256();
            if (!string.Equals(pending.PlanSha256, planSha256, StringComparison.Ordinal) ||
                !string.Equals(currentPlanSha256, planSha256, StringComparison.Ordinal))
                return false;
            authorization = new LiveArcDpsAuthorization(planSha256, pending.Nonce, challenge);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool IsAuthorized()
    {
        lock (_sync)
        {
            if (_authorization is null)
                return false;
            try
            {
                if (string.Equals(_authorization.PlanSha256, GetPendingPlanSha256(), StringComparison.Ordinal))
                    return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
            _authorization = null;
            return false;
        }
    }

    private string GetPendingPlanSha256() =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_pendingPlanPath)));

    private sealed record PendingAuthorization(string PlanSha256, string Nonce);
}

public interface ILiveOfficialArcDpsInstallerLauncher : IPendingInstallerLauncher
{
    void Launch(OfficialArcDpsConfirmation confirmation);
}

public interface ICompatibilityGateLauncher
{
    void LaunchCompatibilityGate();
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
        else if (_confirmation.IsAuthorized() && _inner is ILiveOfficialArcDpsInstallerLauncher liveLauncher)
            liveLauncher.Launch(_confirmation);
        else if (_inner is ICompatibilityGateLauncher compatibilityGateLauncher)
            compatibilityGateLauncher.LaunchCompatibilityGate();
    }
}

public sealed class UpdateNotificationMonitor
{
    private readonly string _updaterRoot;
    private readonly string _pendingPlanPath;
    private readonly Func<CompatibilityDecision> _compatibility;
    private readonly Func<bool> _isGameRunning;
    private readonly OfficialArcDpsConfirmation _officialArcDpsConfirmation;
    private string? _currentResultId;

    public UpdateNotificationMonitor(
        string updaterRoot,
        Func<CompatibilityDecision> compatibility,
        Func<bool>? isGameRunning = null,
        OfficialArcDpsConfirmation? officialArcDpsConfirmation = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(updaterRoot);
        _updaterRoot = Path.GetFullPath(updaterRoot);
        _pendingPlanPath = Path.Combine(_updaterRoot, "pending-update.json");
        _compatibility = compatibility ?? throw new ArgumentNullException(nameof(compatibility));
        _isGameRunning = isGameRunning ?? (() => false);
        _officialArcDpsConfirmation = officialArcDpsConfirmation ?? new(_pendingPlanPath);
    }

    public static UpdateNotificationMonitor CreateDefault(
        Func<CompatibilityDecision> compatibility,
        Func<bool>? isGameRunning = null,
        OfficialArcDpsConfirmation? officialArcDpsConfirmation = null)
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new InvalidOperationException("A private local application-data directory is required for update status.");
        return new UpdateNotificationMonitor(
            Path.Combine(localData, "GW2Citadel", "Updater"),
            compatibility,
            isGameRunning,
            officialArcDpsConfirmation);
    }

    public OfficialArcDpsConfirmation OfficialArcDpsConfirmation => _officialArcDpsConfirmation;

    public bool HasUnacknowledgedResult => !string.IsNullOrWhiteSpace(_currentResultId);

    public UpdateNotification? CurrentPlanAction
    {
        get
        {
            try
            {
                if (!File.Exists(_pendingPlanPath) ||
                    !_officialArcDpsConfirmation.RequiresAuthorization ||
                    _officialArcDpsConfirmation.IsAuthorized())
                    return null;
                ArcObservation? arc = ReadArcObservation();
                return UpdateNotification.ForOfficialArcDps(
                    ReadPendingArcVersion() ?? arc?.Version ?? string.Empty);
            }
            catch (Exception error) when (
                error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                return UpdateNotification.ForActionRequired(
                    "The pending verified update action could not be read safely.");
            }
        }
    }

    public UpdateNotification Current
    {
        get
        {
            try
            {
                UpdateNotification compatibility = UpdateNotification.ForCompatibility(_compatibility());
                UpdateNotification? rollback = ReadRollbackState();
                if (rollback is not null)
                    return rollback;
                UpdateNotification? durableResult = ReadLastUpdateResult();
                if (durableResult is not null &&
                    durableResult.Kind is UpdateNotificationKind.Installed or UpdateNotificationKind.RolledBack)
                    return durableResult;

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

    public UpdateNotification? CurrentResult
    {
        get
        {
            try { return ReadLastUpdateResult(); }
            catch (Exception error) when (
                error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                return UpdateNotification.ForActionRequired(
                    "The last update result could not be verified. Review the updater log before retrying.");
            }
        }
    }

    public void AcknowledgeCurrentResult()
    {
        if (string.IsNullOrWhiteSpace(_currentResultId))
            return;
        string path = Path.Combine(_updaterRoot, "last-update-result.json");
        Directory.CreateDirectory(_updaterRoot);
        using FileStream resultLock = AcquireResultLock();
        if (!File.Exists(path))
            return;
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path)))
        {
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
        }
        _currentResultId = null;
    }

    private FileStream AcquireResultLock()
    {
        string lockPath = Path.Combine(_updaterRoot, "last-update-result.lock");
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            try { return File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { System.Threading.Thread.Sleep(20); }
        }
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
