using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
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
    private readonly OfficialArcDpsConfirmation? _officialArcDpsConfirmation;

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
        Func<CompatibilityDecision>? compatibilityDecision = null,
        OfficialArcDpsConfirmation? officialArcDpsConfirmation = null)
    {
        _coordinator = coordinator;
        _installer = installer;
        _recovery = recovery;
        _appInstallMutex = appInstallMutex;
        _compatibilityDecision = compatibilityDecision ?? (() => CompatibilityDecision.ForUnknownBuild(0));
        _officialArcDpsConfirmation = officialArcDpsConfirmation;
    }

    public Func<CompatibilityDecision> CompatibilitySource => _compatibilityDecision;
    public OfficialArcDpsConfirmation? OfficialArcDpsConfirmation => _officialArcDpsConfirmation;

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
        var cadence = new FixedUpdateCadence(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(30));
        var confirmation = new OfficialArcDpsConfirmation(pendingPlanPath);
        return new UpdateApplicationLifetime(
            new UpdateCoordinator(runner, cadence),
            new ConfirmationGatedPendingInstallerLauncher(
                new PowerShellPendingInstallerLauncher(baseDirectory, Environment.ProcessId, version),
                confirmation),
            new PowerShellUpdateStartupRecovery(baseDirectory, updaterRoot),
            new FileAppInstallMutex(Path.Combine(updaterRoot, "app-install.lock")),
            () => compatibilityGate.Current,
            confirmation);
    }

    /// <summary>
    /// The app no longer runs the retired "Patcher 2" signed add-on feed: its manifests
    /// were signed for the old repository owner and the feed was never published for
    /// the studio, so it only ever paused combat and could disable the plugin on exit.
    /// App updates are handled by <see cref="StudioUpdateService"/>.
    /// </summary>
    public static UpdateApplicationLifetime CreateBuiltInPlugin() =>
        new(
            NoOpUpdateCoordinator.Instance,
            NoOpPendingInstallerLauncher.Instance,
            NoUpdateStartupRecovery.Instance,
            NoAppInstallMutex.Instance,
            () => CompatibilityDecision.ForBuiltInPlugin());

    public static UpdateApplicationLifetime CreatePackageSmoke() =>
        new(
            NoOpUpdateCoordinator.Instance,
            NoOpPendingInstallerLauncher.Instance,
            NoUpdateStartupRecovery.Instance,
            NoAppInstallMutex.Instance,
            () => CompatibilityDecision.ForUnknownBuild(0));
}

internal sealed class NoOpUpdateCoordinator : IUpdateCoordinator
{
    public static NoOpUpdateCoordinator Instance { get; } = new();
    public void Start() { }
    public Task StopAsync() => Task.CompletedTask;
}

internal sealed class NoOpPendingInstallerLauncher : IPendingInstallerLauncher
{
    public static NoOpPendingInstallerLauncher Instance { get; } = new();
    public void Launch() { }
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
        string extensionGate = Path.Combine(updaterRoot, "extension-gate", "extension-gate.json");
        if (File.Exists(extensionGate))
        {
            try
            {
                using JsonDocument gate = JsonDocument.Parse(File.ReadAllBytes(extensionGate));
                string? status = gate.RootElement.TryGetProperty("status", out JsonElement value) &&
                    value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (status is "Prepared" or "RecoveryFailed")
                    return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                return true;
            }
        }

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
        string publicKey = Path.Combine(_baseDirectory, "trust", "patcher2-signing-public.cer");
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
        UseWindowsPowerShellModules(start);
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

    /// <summary>
    /// When Citadel is started from PowerShell 7 (pwsh), the inherited PSModulePath points
    /// Windows PowerShell 5.1 at PowerShell 7's core modules, so built-in cmdlets such as
    /// Get-FileHash fail to load and the update helper dies. Dropping the variable makes
    /// Windows PowerShell rebuild its own default module path.
    /// </summary>
    internal static void UseWindowsPowerShellModules(ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(start);
        start.Environment.Remove("PSModulePath");
    }
}

public sealed class PowerShellPendingInstallerLauncher : ILiveOfficialArcDpsInstallerLauncher, ICompatibilityGateLauncher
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

    public void LaunchCompatibilityGate()
    {
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        if (!File.Exists(script))
            throw new FileNotFoundException("The update helper is missing.", script);
        PowerShellUpdateCheckRunner.StartPowerShell(
            script,
            "-ApplyCompatibilityGate",
            "-InstallRoot", _baseDirectory,
            "-WaitForProcessId", _processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Launch(OfficialArcDpsConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        string pipeName = "GW2Citadel.UpdateConsent." + Environment.ProcessId.ToString(
            System.Globalization.CultureInfo.InvariantCulture) + "." + Convert.ToHexString(
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        using var pipe = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Process helper = LaunchCore(pipeName);
        try
        {
            pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
            AssertConnectedClientIsLaunchedHelper(pipe, helper.Id);
            using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            string requestJson = reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult()
                ?? throw new InvalidDataException("The update helper sent no authorization challenge.");
            LiveAuthorizationRequest? request = JsonSerializer.Deserialize<LiveAuthorizationRequest>(requestJson);
            LiveArcDpsAuthorization? response = null;
            bool authorized = request is not null && confirmation.TryConsumeForHandshake(
                request.PlanSha256,
                request.Challenge,
                out response);
            writer.WriteLine(JsonSerializer.Serialize(
                authorized ? response : new LiveArcDpsAuthorization(string.Empty, string.Empty, request?.Challenge ?? string.Empty)));
            if (!authorized)
                throw new UnauthorizedAccessException("The live arcDPS authorization challenge was rejected.");
            string acknowledgementJson = reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult()
                ?? throw new InvalidDataException("The update helper did not acknowledge authorization consumption.");
            LiveAuthorizationAcknowledgement? acknowledgement =
                JsonSerializer.Deserialize<LiveAuthorizationAcknowledgement>(acknowledgementJson);
            if (acknowledgement is not { Consumed: true } ||
                !string.Equals(acknowledgement.Nonce, response!.Nonce, StringComparison.Ordinal))
                throw new InvalidDataException("The update helper did not durably consume the authorization.");
        }
        catch
        {
            if (!helper.HasExited)
                helper.Kill(entireProcessTree: true);
            throw;
        }
    }

    private Process LaunchCore(string? consentPipeName)
    {
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        if (!File.Exists(script))
            throw new FileNotFoundException("The update helper is missing.", script);
        var arguments = new System.Collections.Generic.List<string>
        {
            "-InstallPendingUpdate",
            "-CurrentVersion", _version,
            "-InstallRoot", _baseDirectory,
            "-WaitForProcessId", _processId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        if (consentPipeName is not null)
        {
            arguments.Add("-ArcDpsConsentPipeName");
            arguments.Add(consentPipeName);
        }
        return PowerShellUpdateCheckRunner.StartPowerShell(script, arguments.ToArray());
    }

    public static void AssertConnectedClientIsLaunchedHelper(
        NamedPipeServerStream pipe,
        int expectedHelperProcessId)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        if (!pipe.IsConnected || expectedHelperProcessId <= 0 ||
            !GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint actualProcessId) ||
            actualProcessId != (uint)expectedHelperProcessId)
            throw new UnauthorizedAccessException(
                "The connected update helper is not the process launched by GW2Citadel.");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out uint clientProcessId);

    private sealed record LiveAuthorizationRequest(string PlanSha256, string Challenge);
    private sealed record LiveAuthorizationAcknowledgement(bool Consumed, string Nonce);
}
