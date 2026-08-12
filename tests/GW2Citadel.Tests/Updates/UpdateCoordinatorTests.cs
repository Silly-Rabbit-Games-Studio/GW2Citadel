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
    public async Task PackageSmokeLifetimeUsesNoProductionUpdaterOrInstallerState()
    {
        UpdateApplicationLifetime lifetime = UpdateApplicationLifetime.CreatePackageSmoke();

        Assert.True(lifetime.Start());
        Assert.Null(lifetime.OfficialArcDpsConfirmation);
        Assert.False(lifetime.CompatibilitySource().CanRunCombat);
        await lifetime.StopAndLaunchInstallerAsync();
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
    public void StartupRecoveryFindsPreparedSimplifyMigrationButIgnoresHistory()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-migration-recovery-" + Guid.NewGuid().ToString("N"));
        string migration = Path.Combine(root, "migrations", "20260811T202122.000Z");
        Directory.CreateDirectory(migration);
        string journal = Path.Combine(migration, "migration.json");
        try
        {
            File.WriteAllText(journal, "{\"schemaVersion\":1,\"status\":\"Committed\"}");
            Assert.False(PowerShellUpdateStartupRecovery.HasIncompleteTransaction(root));

            File.WriteAllText(journal, "{\"schemaVersion\":1,\"status\":\"Committed\",\"cleanupCompletedUtc\":null,\"reservations\":[{\"name\":\"arcdps_bridge.dll\"}]}");
            Assert.True(PowerShellUpdateStartupRecovery.HasIncompleteTransaction(root));

            File.WriteAllText(journal, "{\"schemaVersion\":2,\"status\":\"Committed\",\"cleanupCompletedUtc\":null,\"reservations\":[{\"name\":\"arcdps_bridge.dll\"}]}");
            Assert.False(PowerShellUpdateStartupRecovery.HasIncompleteTransaction(root));

            File.WriteAllText(journal, "{\"schemaVersion\":1,\"status\":\"Prepared\"}");
            Assert.True(PowerShellUpdateStartupRecovery.HasIncompleteTransaction(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
            Path.Combine(root, "trust", "patcher2-signing-public.cer"),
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
            await DeleteTestDirectoryEventuallyAsync(root);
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
            Path.Combine(root, "trust", "patcher2-signing-public.cer"),
            "test");
        try
        {
            var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.13", statePath);

            await runner.RunCheckAsync(CancellationToken.None);

            Assert.Equal(statePath, await File.ReadAllTextAsync(observedPath));
        }
        finally
        {
            await DeleteTestDirectoryEventuallyAsync(root);
        }
    }

    [Fact]
    public async Task StartupGateKeepsCombatPendingWithoutErasingDurableEvidenceUntilFreshCheckPublishes()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-update-test-" + Guid.NewGuid().ToString("N"));
        string trust = Path.Combine(root, "trust");
        Directory.CreateDirectory(trust);
        string statePath = Path.Combine(root, "updater", "compatibility.json");
        string fixturePath = Path.Combine(root, "fresh-compatible.json");
        string startedPath = Path.Combine(root, "started.txt");
        string releasePath = Path.Combine(root, "release.txt");
        var store = new CompatibilityStore(statePath);
        store.Save(CompatibleDecision("170000"));
        await File.WriteAllTextAsync(fixturePath, JsonFor(CompatibleDecision("170001")));
        string Escape(string path) => path.Replace("'", "''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            Path.Combine(root, "GW2Citadel-Self-Repair.ps1"),
            $"param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath,[string]$CompatibilityStatePath) " +
            $"[IO.File]::WriteAllText('{Escape(startedPath)}', 'started'); " +
            $"while (-not (Test-Path -LiteralPath '{Escape(releasePath)}')) {{ Start-Sleep -Milliseconds 10 }}; " +
            $"Copy-Item -LiteralPath '{Escape(fixturePath)}' -Destination $CompatibilityStatePath -Force");
        await File.WriteAllTextAsync(
            Path.Combine(trust, "patcher2-signing-public.cer"),
            "test");
        try
        {
            var gate = new StartupCompatibilityGate(statePath);
            var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.13", statePath, gate);

            Task run = runner.RunCheckAsync(CancellationToken.None);
            while (!File.Exists(startedPath))
                await Task.Delay(10).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(gate.Current.CanRunCombat);
            Assert.Equal(ComponentState.Pending, gate.Current.Extension.State);
            Assert.True(store.Load()!.CanRunCombat);
            Assert.Equal("170000", store.Load()!.Gw2Build.ObservedVersion);
            await File.WriteAllTextAsync(releasePath, "release");
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(gate.Current.CanRunCombat);
            Assert.Equal("170001", gate.Current.Gw2Build.ObservedVersion);
        }
        finally
        {
            await DeleteTestDirectoryEventuallyAsync(root);
        }
    }

    [Fact]
    public async Task MissingOrFailedUpdateHelperNeverPublishesPriorCompatibleState()
    {
        foreach (bool helperExists in new[] { false, true })
        {
            string root = Path.Combine(Path.GetTempPath(), "gw2citadel-update-test-" + Guid.NewGuid().ToString("N"));
            string statePath = Path.Combine(root, "updater", "compatibility.json");
            Directory.CreateDirectory(Path.Combine(root, "trust"));
            var store = new CompatibilityStore(statePath);
            store.Save(CompatibleDecision("170000"));
            if (helperExists)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(root, "GW2Citadel-Self-Repair.ps1"),
                    "param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath,[string]$CompatibilityStatePath) exit 9");
                await File.WriteAllTextAsync(
                    Path.Combine(root, "trust", "patcher2-signing-public.cer"),
                    "test");
            }
            try
            {
                var gate = new StartupCompatibilityGate(statePath);
                var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.13", statePath, gate);

                if (helperExists)
                    await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCheckAsync(CancellationToken.None));
                else
                    await runner.RunCheckAsync(CancellationToken.None);

                Assert.False(gate.Current.CanRunCombat);
                Assert.Equal(ComponentState.Pending, gate.Current.Extension.State);
                Assert.False(store.LoadOrPending(0).CanRunCombat);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LaterCheckKeepsPublishedDecisionUntilDurableStateBecomesPending()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-update-test-" + Guid.NewGuid().ToString("N"));
        string trust = Path.Combine(root, "trust");
        Directory.CreateDirectory(trust);
        string statePath = Path.Combine(root, "updater", "compatibility.json");
        string compatibleFixture = Path.Combine(root, "compatible.json");
        string pendingFixture = Path.Combine(root, "pending.json");
        string startedPath = Path.Combine(root, "started.txt");
        string publishPath = Path.Combine(root, "publish.txt");
        string publishedPath = Path.Combine(root, "published.txt");
        string releasePath = Path.Combine(root, "release.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        await File.WriteAllTextAsync(compatibleFixture, JsonFor(CompatibleDecision("170001")));
        await File.WriteAllTextAsync(pendingFixture, JsonFor(CompatibilityDecision.ForUnknownBuild(170002)));
        await File.WriteAllTextAsync(Path.Combine(trust, "patcher2-signing-public.cer"), "test");
        string Escape(string path) => path.Replace("'", "''", StringComparison.Ordinal);
        string scriptPath = Path.Combine(root, "GW2Citadel-Self-Repair.ps1");
        Task? laterCheck = null;
        try
        {
            await File.WriteAllTextAsync(
                scriptPath,
                $"param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath,[string]$CompatibilityStatePath) " +
                $"Copy-Item -LiteralPath '{Escape(compatibleFixture)}' -Destination $CompatibilityStatePath -Force");
            var gate = new StartupCompatibilityGate(statePath);
            var runner = new PowerShellUpdateCheckRunner(root, "0.2.0-preview.13", statePath, gate);
            await runner.RunCheckAsync(CancellationToken.None);
            Assert.True(gate.Current.CanRunCombat);

            await File.WriteAllTextAsync(
                scriptPath,
                $"param([switch]$RunProductionUpdateCheck,[string]$CurrentVersion,[string]$InstallRoot,[string]$PublicKeyPath,[string]$CompatibilityStatePath) " +
                $"[IO.File]::WriteAllText('{Escape(startedPath)}', 'started'); " +
                $"while (-not (Test-Path -LiteralPath '{Escape(publishPath)}')) {{ Start-Sleep -Milliseconds 10 }}; " +
                $"Copy-Item -LiteralPath '{Escape(pendingFixture)}' -Destination $CompatibilityStatePath -Force; " +
                $"[IO.File]::WriteAllText('{Escape(publishedPath)}', 'published'); " +
                $"while (-not (Test-Path -LiteralPath '{Escape(releasePath)}')) {{ Start-Sleep -Milliseconds 10 }}");
            laterCheck = runner.RunCheckAsync(CancellationToken.None);
            while (!File.Exists(startedPath))
                await Task.Delay(10).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(gate.Current.CanRunCombat);
            await File.WriteAllTextAsync(publishPath, "publish");
            while (!File.Exists(publishedPath))
                await Task.Delay(10).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(gate.Current.CanRunCombat);
            Assert.Equal("170002", gate.Current.Gw2Build.ObservedVersion);
            await File.WriteAllTextAsync(releasePath, "release");
            await laterCheck.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (laterCheck is { IsCompleted: false })
            {
                await File.WriteAllTextAsync(releasePath, "release");
                try { await laterCheck.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch { }
            }
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static string JsonFor(CompatibilityDecision decision)
    {
        string root = Path.Combine(Path.GetTempPath(), "gw2citadel-json-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "compatibility.json");
        try
        {
            new CompatibilityStore(path).Save(decision);
            return File.ReadAllText(path);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task DeleteTestDirectoryEventuallyAsync(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception error) when (
                attempt < 20 && error is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(50);
            }
        }
    }

    private static CompatibilityDecision CompatibleDecision(string gameBuild)
    {
        var checkedAt = new DateTimeOffset(2026, 8, 11, 15, 0, 0, TimeSpan.Zero);
        ComponentDecision Compatible(string observed, string required) =>
            new(ComponentState.Compatible, "Verified compatibility evidence.", observed, required, checkedAt, CanRun: true);
        return new CompatibilityDecision(
            Compatible(gameBuild, gameBuild),
            Compatible("2026-08-11", "2026-08-11"),
            Compatible("0.2.0-preview.13", "0.2.0-preview.13"),
            Compatible("2", "2"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"));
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
