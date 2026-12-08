using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Updates;

public sealed class StudioUpdateServiceTests
{
    private static readonly Version Installed = new(0, 2, 9, 6);
    private static StudioRelease Offer(int patch) => new(new Version(0, 2, 9, patch),
        new Uri("https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/test/app.zip"), new string('a', 64), 123);

    [Fact]
    public async Task StartupChecksImmediatelyAndClosingCancelsThePendingCheck()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new StudioUpdateService(Installed, async token =>
        {
            started.SetResult(token);
            await Task.Delay(Timeout.Infinite, token);
            return null;
        }, (_, _) => throw new InvalidOperationException("Unexpected staging"));
        Assert.Equal(TimeSpan.FromMinutes(10), StudioUpdateService.CheckInterval);
        service.Start();
        service.Start();
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task check = service.CheckNowAsync();
        service.Dispose();
        await check.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(token.IsCancellationRequested);
        Assert.Null(service.ReadyVersion);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task EqualAndOlderReleasesNeverStage(int patch)
    {
        using var service = new StudioUpdateService(Installed,
            _ => Task.FromResult<StudioRelease?>(Offer(patch)), (_, _) => throw new InvalidOperationException("Unexpected staging"));
        await service.CheckNowAsync();
        Assert.Null(service.ReadyVersion);
        Assert.Null(await service.PrepareRestartAsync());
        Assert.Contains("up to date", service.Status);
    }

    [Fact]
    public async Task ConcurrentChecksShareOneDownloadAndExplicitRestartReverifies()
    {
        var received = new TaskCompletionSource<StudioRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int fetches = 0, stages = 0, changes = 0;
        using var service = new StudioUpdateService(Installed, _ => { fetches++; return received.Task; },
            (_, _) => Task.FromResult($"verified-{++stages}"));
        service.Changed += () => Interlocked.Increment(ref changes);
        Task check = service.CheckNowAsync();
        Assert.Same(check, service.CheckNowAsync());
        received.SetResult(Offer(10));
        await check;

        Assert.Equal(1, fetches);
        Assert.Equal(1, stages);
        Assert.Equal("0.2.9.10", service.ReadyVersion);
        Assert.True(changes >= 2);
        await service.CheckNowAsync();
        Assert.Equal(1, stages);
        Assert.Equal("verified-2", await service.PrepareRestartAsync());
    }

    [Fact]
    public async Task VerificationFailureBlocksRestartAndAnotherCheckRetries()
    {
        int stages = 0;
        using var service = new StudioUpdateService(Installed, _ => Task.FromResult<StudioRelease?>(Offer(7)),
            (_, _) => ++stages == 2 ? throw new InvalidDataException("Changed executable") : Task.FromResult("verified"));
        await service.CheckNowAsync();
        Assert.Null(await service.PrepareRestartAsync());
        Assert.Null(service.ReadyVersion);
        Assert.Contains("Changed executable", service.Status);
        await service.CheckNowAsync();
        Assert.Equal("0.2.9.7", service.ReadyVersion);
        Assert.Equal(3, stages);
    }

    [Fact]
    public async Task WithdrawnOfferClearsReadyStateAndFeedErrorsSurfaceInStatus()
    {
        StudioRelease? release = Offer(7);
        bool fail = false;
        using var service = new StudioUpdateService(Installed,
            _ => fail ? throw new IOException("Offline") : Task.FromResult<StudioRelease?>(release), (_, _) => Task.FromResult("verified"));
        await service.CheckNowAsync();
        release = null;
        await service.CheckNowAsync();
        Assert.Null(service.ReadyVersion);
        fail = true;
        await service.CheckNowAsync();
        Assert.Contains("Offline", service.Status);
    }
}
