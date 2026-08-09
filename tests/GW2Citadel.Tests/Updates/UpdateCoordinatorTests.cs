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
        cadence.Signal();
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

        lifetime.Start();
        await lifetime.StopAndLaunchInstallerAsync();

        Assert.Equal(new[] { "start", "stop", "installer" }, events);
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

        public int CallCount { get; private set; }
        public CancellationToken LastToken { get; private set; }

        public async Task RunCheckAsync(CancellationToken cancellationToken)
        {
            LastToken = cancellationToken;
            CallCount++;
            _calls.Release();
            using var registration = cancellationToken.Register(() => _current.TrySetCanceled(cancellationToken));
            try { await _current.Task; }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            finally { _completed.TrySetResult(); }
        }

        public void CompleteCurrent() => _current.TrySetResult();

        public async Task WaitForCallsAsync(int expected)
        {
            while (CallCount < expected)
                await _calls.WaitAsync(TimeSpan.FromSeconds(3));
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
}
