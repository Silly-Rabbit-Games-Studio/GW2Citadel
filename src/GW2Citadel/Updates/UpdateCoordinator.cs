using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace GW2Citadel.Updates;

public interface IUpdateCheckRunner
{
    Task RunCheckAsync(CancellationToken cancellationToken);
}

public interface IUpdateCadence
{
    Task WaitForNextAsync(CancellationToken cancellationToken);
}

public interface IUpdateCoordinator
{
    void Start();
    Task StopAsync();
}

public interface IPendingInstallerLauncher
{
    void Launch();
}

public interface IUpdateStartupRecovery
{
    bool Recover();
}

public interface IAppInstallMutex
{
    void Acquire();
    void Release();
}

public sealed class FixedUpdateCadence : IUpdateCadence
{
    private readonly DateTimeOffset _startup;
    private readonly TimeSpan _interval;
    private long _nextTick = 1;

    public FixedUpdateCadence(DateTimeOffset startup, TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval));
        _startup = startup;
        _interval = interval;
    }

    public DateTimeOffset GetScheduledTime(long tick)
    {
        if (tick < 1)
            throw new ArgumentOutOfRangeException(nameof(tick));
        return _startup.AddTicks(checked(_interval.Ticks * tick));
    }

    public async Task WaitForNextAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset due = GetScheduledTime(_nextTick++);
        TimeSpan delay = due - DateTimeOffset.UtcNow;
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        else
            cancellationToken.ThrowIfCancellationRequested();
    }
}

public sealed class UpdateCoordinator : IUpdateCoordinator
{
    private readonly IUpdateCheckRunner _runner;
    private readonly IUpdateCadence _cadence;
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private Task? _activeCheck;

    public UpdateCoordinator(IUpdateCheckRunner runner, IUpdateCadence cadence)
    {
        _runner = runner;
        _cadence = cadence;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_stop is not null)
                return;
            _stop = new CancellationTokenSource();
            StartCheckIfIdle(_stop.Token);
            _loop = RunLoopAsync(_stop.Token);
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await _cadence.WaitForNextAsync(cancellationToken).ConfigureAwait(false);
                lock (_gate)
                    StartCheckIfIdle(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void StartCheckIfIdle(CancellationToken cancellationToken)
    {
        if (_activeCheck is { IsCompleted: false })
            return;
        _activeCheck = RunCheckContainedAsync(cancellationToken);
    }

    private async Task RunCheckContainedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _runner.RunCheckAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Debug.WriteLine($"GW2Citadel update check failed: {error.Message}");
        }
    }

    public async Task StopAsync()
    {
        Task? loop;
        Task? active;
        CancellationTokenSource? stop;
        lock (_gate)
        {
            stop = _stop;
            if (stop is null)
                return;
            stop.Cancel();
            loop = _loop;
            active = _activeCheck;
            _stop = null;
            _loop = null;
            _activeCheck = null;
        }

        try
        {
            if (loop is not null)
                await loop.ConfigureAwait(false);
            if (active is not null)
                await active.ConfigureAwait(false);
        }
        finally
        {
            stop.Dispose();
        }
    }
}

public sealed class UpdateApplicationLifetime
{
    private readonly IUpdateCoordinator _coordinator;
    private readonly IPendingInstallerLauncher _installer;
    private readonly IUpdateStartupRecovery _recovery;
    private readonly IAppInstallMutex _appInstallMutex;
    private readonly Func<CompatibilityDecision> _compatibilityDecision;

    public UpdateApplicationLifetime(IUpdateCoordinator coordinator, IPendingInstallerLauncher installer)
        : this(
            coordinator,
            installer,
            NoUpdateStartupRecovery.Instance,
            NoAppInstallMutex.Instance,
            () => CompatibilityDecision.ForUnknownBuild(0))
    {
    }

    public UpdateApplicationLifetime(
        IUpdateCoordinator coordinator,
        IPendingInstallerLauncher installer,
        IUpdateStartupRecovery recovery,
        IAppInstallMutex appInstallMutex,
        Func<CompatibilityDecision>? compatibilityDecision = null)
    {
        _coordinator = coordinator;
        _installer = installer;
        _recovery = recovery;
        _appInstallMutex = appInstallMutex;
        _compatibilityDecision = compatibilityDecision ?? (() => CompatibilityDecision.ForUnknownBuild(0));
    }

    public Func<CompatibilityDecision> CompatibilitySource => _compatibilityDecision;

    public bool Start()
    {
        if (!_recovery.Recover())
            return false;
        _appInstallMutex.Acquire();
        try
        {
            _coordinator.Start();
        }
        catch
        {
            _appInstallMutex.Release();
            throw;
        }
        return true;
    }

    public async Task StopAndLaunchInstallerAsync()
    {
        await _coordinator.StopAsync().ConfigureAwait(false);
        _appInstallMutex.Release();
        _installer.Launch();
    }

    public static UpdateApplicationLifetime CreateDefault()
    {
        string version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("GW2Citadel has no authoritative informational version.");
        string baseDirectory = AppContext.BaseDirectory;
        string updaterRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GW2Citadel",
            "Updater");
        string compatibilityStatePath = Path.Combine(updaterRoot, "compatibility.json");
        string pendingPlanPath = Path.Combine(updaterRoot, "pending-update.json");
        var compatibilityGate = new StartupCompatibilityGate(compatibilityStatePath);
        var runner = new PowerShellUpdateCheckRunner(
            baseDirectory,
            version,
            compatibilityStatePath,
            compatibilityGate);
        var cadence = new FixedUpdateCadence(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(20));
        return new UpdateApplicationLifetime(
            new UpdateCoordinator(runner, cadence),
            new ConfirmationGatedPendingInstallerLauncher(
                new PowerShellPendingInstallerLauncher(baseDirectory, Environment.ProcessId, version),
                new OfficialArcDpsConfirmation(pendingPlanPath)),
            new PowerShellUpdateStartupRecovery(baseDirectory, updaterRoot),
            new FileAppInstallMutex(Path.Combine(updaterRoot, "app-install.lock")),
            () => compatibilityGate.Current);
    }
}

internal sealed class NoUpdateStartupRecovery : IUpdateStartupRecovery
{
    public static NoUpdateStartupRecovery Instance { get; } = new();
    public bool Recover() => true;
}

internal sealed class NoAppInstallMutex : IAppInstallMutex
{
    public static NoAppInstallMutex Instance { get; } = new();
    public void Acquire() { }
    public void Release() { }
}

public sealed class FileAppInstallMutex : IAppInstallMutex
{
    private readonly string _path;
    private FileStream? _lease;

    public FileAppInstallMutex(string path) => _path = path;

    public void Acquire()
    {
        if (_lease is not null)
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)
            ?? throw new InvalidOperationException("The app/install mutex has no parent directory."));
        try
        {
            _lease = File.Open(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error)
        {
            throw new InvalidOperationException(
                "Another GW2Citadel application or installer owns the update window.",
                error);
        }
    }

    public void Release()
    {
        _lease?.Dispose();
        _lease = null;
    }
}

public sealed class PowerShellUpdateStartupRecovery : IUpdateStartupRecovery
{
    private readonly string _baseDirectory;
    private readonly string _updaterRoot;

    public PowerShellUpdateStartupRecovery(string baseDirectory, string updaterRoot)
    {
        _baseDirectory = baseDirectory;
        _updaterRoot = updaterRoot;
    }

    public bool Recover()
    {
        if (!HasIncompleteTransaction(_updaterRoot))
            return true;
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        if (!File.Exists(script))
            throw new InvalidOperationException("An incomplete update exists but its recovery helper is missing.");
        string executable = Path.Combine(_baseDirectory, "GW2Citadel.exe");
        using Process process = PowerShellUpdateCheckRunner.StartPowerShell(
            script,
            "-RecoverIncompleteUpdate",
            "-InstallRoot", _baseDirectory,
            "-WaitForProcessId", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-RelaunchPath", executable);
        return false;
    }

    public static bool HasIncompleteTransaction(string updaterRoot)
    {
        if (File.Exists(Path.Combine(updaterRoot, "backups", "active-transaction.json")))
            return true;

        string migrationsRoot = Path.Combine(updaterRoot, "migrations");
        if (!Directory.Exists(migrationsRoot))
            return false;
        foreach (string migrationDirectory in Directory.EnumerateDirectories(
            migrationsRoot,
            "*",
            SearchOption.TopDirectoryOnly))
        {
            var directory = new DirectoryInfo(migrationDirectory);
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
            string journalPath = Path.Combine(migrationDirectory, "migration.json");
            if (!File.Exists(journalPath))
                continue;
            try
            {
                using JsonDocument journal = JsonDocument.Parse(File.ReadAllBytes(journalPath));
                JsonElement root = journal.RootElement;
                bool currentSchema = root.TryGetProperty("schemaVersion", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number && schema.GetInt32() == 1;
                string? statusValue = root.TryGetProperty("status", out JsonElement status) && status.ValueKind == JsonValueKind.String
                    ? status.GetString()
                    : null;
                if (currentSchema && statusValue is ("Prepared" or "RecoveryFailed"))
                    return true;
                if (currentSchema && statusValue == "Committed" &&
                    root.TryGetProperty("reservations", out JsonElement reservations) && reservations.ValueKind == JsonValueKind.Array && reservations.GetArrayLength() > 0 &&
                    (!root.TryGetProperty("cleanupCompletedUtc", out JsonElement cleanup) || cleanup.ValueKind == JsonValueKind.Null ||
                    (cleanup.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(cleanup.GetString()))))
                    return true;
            }
            catch (JsonException)
            {
                return true;
            }
            catch (IOException)
            {
                return true;
            }
        }
        return false;
    }
}

public sealed class PowerShellUpdateCheckRunner : IUpdateCheckRunner
{
    private readonly string _baseDirectory;
    private readonly string _version;
    private readonly string? _compatibilityStatePath;
    private readonly StartupCompatibilityGate? _compatibilityGate;

    public PowerShellUpdateCheckRunner(
        string baseDirectory,
        string version,
        string? compatibilityStatePath = null,
        StartupCompatibilityGate? compatibilityGate = null)
    {
        _baseDirectory = baseDirectory;
        _version = version;
        _compatibilityStatePath = compatibilityStatePath;
        _compatibilityGate = compatibilityGate;
    }

    public async Task RunCheckAsync(CancellationToken cancellationToken)
    {
        _compatibilityGate?.BeginCheck();
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        string publicKey = Path.Combine(_baseDirectory, "trust", "visible-marker-preview-signing-public.cer");
        if (!File.Exists(script) || !File.Exists(publicKey))
        {
            _compatibilityGate?.FailCheck();
            return;
        }

        var arguments = new System.Collections.Generic.List<string>
        {
            "-RunProductionUpdateCheck",
            "-CurrentVersion", _version,
            "-InstallRoot", _baseDirectory,
            "-PublicKeyPath", publicKey
        };
        if (!string.IsNullOrWhiteSpace(_compatibilityStatePath))
        {
            arguments.Add("-CompatibilityStatePath");
            arguments.Add(_compatibilityStatePath);
        }

        try
        {
            using Process process = StartPowerShell(script, arguments.ToArray());
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await TerminateAndWaitAsync(process, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                throw;
            }
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Update check exited with code {process.ExitCode}.");
            _compatibilityGate?.PublishCompletedCheck();
        }
        catch
        {
            _compatibilityGate?.FailCheck();
            throw;
        }
    }

    internal static async Task TerminateAndWaitAsync(Process process, TimeSpan timeout)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        using var wait = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            throw new TimeoutException("The cancelled update helper did not exit within the cleanup window.");
        }
    }

    internal static Process StartPowerShell(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(script) ?? AppContext.BaseDirectory
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(script);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new InvalidOperationException("Unable to start the update helper.");
    }
}

public sealed class PowerShellPendingInstallerLauncher : IOfficialArcDpsProofInstallerLauncher
{
    private readonly string _baseDirectory;
    private readonly int _processId;
    private readonly string _version;

    public PowerShellPendingInstallerLauncher(string baseDirectory, int processId, string version)
    {
        _baseDirectory = baseDirectory;
        _processId = processId;
        _version = version;
    }

    public void Launch()
    {
        LaunchCore(null);
    }

    public void Launch(OfficialArcDpsProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        LaunchCore(proof);
    }

    private void LaunchCore(OfficialArcDpsProof? proof)
    {
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        if (!File.Exists(script))
            return;
        var arguments = new System.Collections.Generic.List<string>
        {
            "-InstallPendingUpdate",
            "-CurrentVersion", _version,
            "-InstallRoot", _baseDirectory,
            "-WaitForProcessId", _processId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        if (proof is not null)
        {
            arguments.Add("-ArcDpsConsentPath");
            arguments.Add(proof.Path);
            arguments.Add("-ArcDpsConsentSha256");
            arguments.Add(proof.Sha256);
            arguments.Add("-ArcDpsConsentNonce");
            arguments.Add(proof.Nonce);
        }
        _ = PowerShellUpdateCheckRunner.StartPowerShell(script, arguments.ToArray());
    }
}
