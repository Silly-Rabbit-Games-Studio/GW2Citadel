using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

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

    public UpdateApplicationLifetime(IUpdateCoordinator coordinator, IPendingInstallerLauncher installer)
    {
        _coordinator = coordinator;
        _installer = installer;
    }

    public void Start() => _coordinator.Start();

    public async Task StopAndLaunchInstallerAsync()
    {
        await _coordinator.StopAsync().ConfigureAwait(false);
        _installer.Launch();
    }

    public static UpdateApplicationLifetime CreateDefault()
    {
        string version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.2.0-preview.5";
        string baseDirectory = AppContext.BaseDirectory;
        var runner = new PowerShellUpdateCheckRunner(baseDirectory, version);
        var cadence = new FixedUpdateCadence(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(20));
        return new UpdateApplicationLifetime(
            new UpdateCoordinator(runner, cadence),
            new PowerShellPendingInstallerLauncher(baseDirectory, Environment.ProcessId, version));
    }
}

public sealed class PowerShellUpdateCheckRunner : IUpdateCheckRunner
{
    private readonly string _baseDirectory;
    private readonly string _version;

    public PowerShellUpdateCheckRunner(string baseDirectory, string version)
    {
        _baseDirectory = baseDirectory;
        _version = version;
    }

    public async Task RunCheckAsync(CancellationToken cancellationToken)
    {
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        string publicKey = Path.Combine(_baseDirectory, "trust", "visible-marker-preview-signing-public.cer");
        if (!File.Exists(script) || !File.Exists(publicKey))
            return;

        using Process process = StartPowerShell(
            script,
            "-RunProductionUpdateCheck",
            "-CurrentVersion", _version,
            "-InstallRoot", _baseDirectory,
            "-PublicKeyPath", publicKey);
        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
        });
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Update check exited with code {process.ExitCode}.");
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

public sealed class PowerShellPendingInstallerLauncher : IPendingInstallerLauncher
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
        string script = Path.Combine(_baseDirectory, "GW2Citadel-Self-Repair.ps1");
        if (!File.Exists(script))
            return;
        _ = PowerShellUpdateCheckRunner.StartPowerShell(
            script,
            "-InstallPendingUpdate",
            "-CurrentVersion", _version,
            "-InstallRoot", _baseDirectory,
            "-WaitForProcessId", _processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
