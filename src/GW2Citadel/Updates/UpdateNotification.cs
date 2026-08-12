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

    public void Authorize()
    {
        if (!RequiresAuthorization)
            throw new InvalidOperationException("The pending update does not contain an official arcDPS replacement.");

        string planSha256 = GetPendingPlanSha256();
        string? directory = Path.GetDirectoryName(_confirmationPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("The arcDPS confirmation requires a private updater directory.");
        Directory.CreateDirectory(directory);
        string incoming = Path.Combine(
            directory,
            ".official-arcdps-confirmation-" + Guid.NewGuid().ToString("N") + ".tmp");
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
                JsonSerializer.Serialize(stream, new ConfirmationDocument(1, planSha256, DateTimeOffset.UtcNow));
                stream.Flush(flushToDisk: true);
            }
            File.Move(incoming, _confirmationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(incoming))
                File.Delete(incoming);
        }
    }

    public bool IsAuthorized()
    {
        if (!RequiresAuthorization || !File.Exists(_confirmationPath))
            return false;
        try
        {
            ConfirmationDocument? confirmation = JsonSerializer.Deserialize<ConfirmationDocument>(
                File.ReadAllBytes(_confirmationPath));
            return confirmation is { SchemaVersion: 1 } &&
                string.Equals(confirmation.PendingPlanSha256, GetPendingPlanSha256(), StringComparison.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private string GetPendingPlanSha256() =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_pendingPlanPath)));

    private sealed record ConfirmationDocument(
        int SchemaVersion,
        string PendingPlanSha256,
        DateTimeOffset ConfirmedAt);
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
        if (_confirmation.CanInstallPendingUpdate)
            _inner.Launch();
    }
}

public sealed class UpdateNotificationMonitor
{
    private readonly string _updaterRoot;
    private readonly string _pendingPlanPath;
    private readonly Func<CompatibilityDecision> _compatibility;
    private readonly Func<bool> _isGameRunning;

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

    public UpdateNotification Current
    {
        get
        {
            try
            {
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
