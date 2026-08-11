using System.Diagnostics;
using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class UpdateCoordinatorTests
{
    [Fact]
    public void FixedCadenceIsAnchoredToStartupInsteadOfCompletion()
    {
        var startup = new DateTimeOffset(2026, 8, 9, 12, 0, 0, TimeSpan.FromHours(-5));
        var cadence = new FixedUpdateCadence(startup, TimeSpan.FromMinutes(20));

        Assert.Equal(startup.AddMinutes(20), cadence.GetScheduledTime(1));
        Assert.Equal(startup.AddMinutes(40), cadence.GetScheduledTime(2));
        Assert.Equal(startup.AddMinutes(60), cadence.GetScheduledTime(3));
    }

    [Fact]
    public async Task CoordinatorChecksImmediatelySkipsOverlapAndStopsWithLifetime()
    {
        var cadence = new ManualCadence();
        var runner = new BlockingRunner();
        var coordinator = new UpdateCoordinator(runner, cadence);

        coordinator.Start();
        await runner.WaitForCallsAsync(1);
        cadence.Signal();
        await Task.Delay(50);
        Assert.Equal(1, runner.CallCount);

        runner.CompleteCurrent();
        await runner.WaitForCompletionAsync();
        for (int attempt = 0; attempt < 20 && runner.CallCount < 2; attempt++)
        {
            cadence.Signal();
            await Task.Delay(10);
        }
        await runner.WaitForCallsAsync(2);

        await coordinator.StopAsync();
        Assert.True(runner.LastToken.IsCancellationRequested);
        Assert.True(cadence.Stopped);
    }

    [Fact]
    public async Task ApplicationLifetimeStartsCoordinatorThenStopsBeforePostCloseInstaller()
    {
        var events = new List<string>();
        var coordinator = new RecordingCoordinator(events);
        var installer = new RecordingInstaller(events);
        var lifetime = new UpdateApplicationLifetime(coordinator, installer);

        Assert.True(lifetime.Start());
        await lifetime.StopAndLaunchInstallerAsync();

        Assert.Equal(new[] { "start", "stop", "installer" }, events);
    }

    [Fact]
    public async Task ApplicationLifetimeRecoversThenOwnsCrossProcessLeaseUntilInstallerLaunch()
    {
        var events = new List<string>();
        var lifetime = new UpdateApplicationLifetime(
            new RecordingCoordinator(events),
            new RecordingInstaller(events),
            new RecordingRecovery(events),
            new RecordingAppInstallMutex(events));

        Assert.True(lifetime.Start());
        await lifetime.StopAndLaunchInstallerAsync();

        Assert.Equal(
            new[] { "recover", "acquire", "start", "stop", "release", "installer" },
            events);
    }

    [Fact]
    public void ApplicationLifetimeStopsBeforeLeaseAndCoordinatorWhenRecoveryNeedsCleanRelaunch()
    {
        var events = new List<string>();
        var lifetime = new UpdateApplicationLifetime(
            new RecordingCoordinator(events),
            new RecordingInstaller(events),
            new RecordingRecovery(events, canContinue: false),
            new RecordingAppInstallMutex(events));

        Assert.False(lifetime.Start());

        Assert.Equal(new[] { "recover" }, events);
    }

    [Fact]
    public async Task CancelledPowerShellCheckWaitsUntilKilledProcessHasExited()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "trust"));
        string pidPath = Path.Combine(root, "pid.txt");
        string escapedPidPath = pidPath.Replace("'", "''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            Path.Combine(root, "GW2Citadel-Self-Repair.ps1"),
            $"param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath) [IO.File]::WriteAllText('{escapedPidPath}', [string]$PID); Start-Sleep -Seconds 60");
        await File.WriteAllTextAsync(
            Path.Combine(root, "trust", "visible-marker-preview-signing-public.cer"),
            "test");
        try
        {
            var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.6");
            using var stop = new CancellationTokenSource();
            Task run = runner.RunCheckAsync(stop.Token);
            while (!File.Exists(pidPath))
                await Task.Delay(10).WaitAsync(TimeSpan.FromSeconds(5));
            int processId = int.Parse(await File.ReadAllTextAsync(pidPath), System.Globalization.CultureInfo.InvariantCulture);

            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

            Assert.Throws<ArgumentException>(() => Process.GetProcessById(processId));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PowerShellCheckReceivesTheCompatibilityStatePath()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "trust"));
        string statePath = Path.Combine(root, "updater", "compatibility.json");
        string observedPath = Path.Combine(root, "observed-state-path.txt");
        string escapedObservedPath = observedPath.Replace("'", "''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            Path.Combine(root, "GW2Citadel-Self-Repair.ps1"),
            $"param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath,[string]$CompatibilityStatePath) [IO.File]::WriteAllText('{escapedObservedPath}', $CompatibilityStatePath)");
        await File.WriteAllTextAsync(
            Path.Combine(root, "trust", "visible-marker-preview-signing-public.cer"),
            "test");
        try
        {
            var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.13", statePath);

            await runner.RunCheckAsync(CancellationToken.None);

            Assert.Equal(statePath, await File.ReadAllTextAsync(observedPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class ManualCadence : IUpdateCadence
    {
        private readonly SemaphoreSlim _ticks = new(0);
        public bool Stopped { get; private set; }

        public void Signal() => _ticks.Release();

        public async Task WaitForNextAsync(CancellationToken cancellationToken)
        {
            try { await _ticks.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { Stopped = true; throw; }
        }
    }

    private sealed class BlockingRunner : IUpdateCheckRunner
    {
        private readonly SemaphoreSlim _calls = new(0);
        private TaskCompletionSource _current = NewCompletion();
        private TaskCompletionSource _completed = NewCompletion();
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);
        public CancellationToken LastToken { get; private set; }

        public async Task RunCheckAsync(CancellationToken cancellationToken)
        {
            LastToken = cancellationToken;
            Interlocked.Increment(ref _callCount);
            _calls.Release();
            using var registration = cancellationToken.Register(() => _current.TrySetCanceled(cancellationToken));
            try { await _current.Task; }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally { _completed.TrySetResult(); }
        }

        public void CompleteCurrent() => _current.TrySetResult();

        public async Task WaitForCallsAsync(int expected)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (CallCount < expected)
                await _calls.WaitAsync(timeout.Token);
        }

        public async Task WaitForCompletionAsync()
        {
            await _completed.Task.WaitAsync(TimeSpan.FromSeconds(3));
            _current = NewCompletion();
            _completed = NewCompletion();
        }

        private static TaskCompletionSource NewCompletion() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RecordingCoordinator(List<string> events) : IUpdateCoordinator
    {
        public void Start() => events.Add("start");
        public Task StopAsync()
        {
            events.Add("stop");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingInstaller(List<string> events) : IPendingInstallerLauncher
    {
        public void Launch() => events.Add("installer");
    }

    private sealed class RecordingRecovery(List<string> events, bool canContinue = true) : IUpdateStartupRecovery
    {
        public bool Recover()
        {
            events.Add("recover");
            return canContinue;
        }
    }

    private sealed class RecordingAppInstallMutex(List<string> events) : IAppInstallMutex
    {
        public void Acquire() => events.Add("acquire");
        public void Release() => events.Add("release");
    }
}
