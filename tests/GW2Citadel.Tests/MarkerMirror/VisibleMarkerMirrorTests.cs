using System.Numerics;
using GW2Citadel.Core;
using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;
using Xunit;

namespace GW2Citadel.Tests.MarkerMirror;

public sealed class VisibleMarkerMirrorTests
{
    private const uint Terrain = 0xff506450;
    private const uint Boundary = 0xff101010;
    private const uint PlayerMarker = 0xfff0f0f0;
    private const uint CommanderPink = 0xffff36c9;
    private static readonly VisibleMarkerSettings EnabledSettings = new(Enabled: true);

    [Fact]
    public async Task UpdateAsyncClearsConfirmedMarkersWithoutCapturingWhenDisabled()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MarkerMirrorSnapshot ready = await ConfirmCommanderAsync(mirror, capture, time, mapId: 15);
        int captureCount = capture.CaptureCount;

        MarkerMirrorSnapshot paused = await mirror.UpdateAsync(
            State(uiTick: 5, mapId: 15),
            new VisibleMarkerSettings(),
            CancellationToken.None);

        Assert.Single(ready.Markers);
        Assert.Equal(MarkerMirrorStatus.Paused, paused.Status);
        Assert.Empty(paused.Markers);
        Assert.Equal(15, paused.MapId);
        Assert.Equal(captureCount, capture.CaptureCount);
    }

    [Fact]
    public async Task UpdateAsyncClearsConfirmedMarkersWhenGameWindowIsMinimized()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        await ConfirmCommanderAsync(mirror, capture, time, mapId: 15);
        capture.Enqueue(MinimapCaptureResult.Minimized());
        time.Advance(EnabledSettings.CaptureInterval);

        MarkerMirrorSnapshot paused = await mirror.UpdateAsync(
            State(uiTick: 5, mapId: 15),
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(MarkerMirrorStatus.Paused, paused.Status);
        Assert.Empty(paused.Markers);
    }

    [Fact]
    public async Task UpdateAsyncReportsUnavailableAndClearsMarkersWhenCaptureFails()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        await ConfirmCommanderAsync(mirror, capture, time, mapId: 15);
        capture.Enqueue(MinimapCaptureResult.Unavailable());
        time.Advance(EnabledSettings.CaptureInterval);

        MarkerMirrorSnapshot unavailable = await mirror.UpdateAsync(
            State(uiTick: 5, mapId: 15),
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(MarkerMirrorStatus.Unavailable, unavailable.Status);
        Assert.Empty(unavailable.Markers);
    }

    [Fact]
    public async Task UpdateAsyncRejectsCapturedFrameWhoseDimensionsDoNotMatchGeometry()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MumbleState state = State(uiTick: 1, mapId: 15);
        capture.Enqueue(Frame(state, frameWidth: state.CompassWidth - 1));

        MarkerMirrorSnapshot snapshot = await mirror.UpdateAsync(
            state,
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(MarkerMirrorStatus.Calibrating, snapshot.Status);
        Assert.Empty(snapshot.Markers);
    }

    [Fact]
    public async Task UpdateAsyncPublishesMarkerOnlyAfterTwoConsecutiveRecognizedFrames()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);

        MarkerMirrorSnapshot first = await UpdateWithFrameAsync(mirror, capture, time, State(1, 15));
        MarkerMirrorSnapshot second = await UpdateWithFrameAsync(mirror, capture, time, State(2, 15));
        MarkerMirrorSnapshot firstRecognized = await UpdateWithFrameAsync(mirror, capture, time, State(3, 15));
        MarkerMirrorSnapshot confirmed = await UpdateWithFrameAsync(mirror, capture, time, State(4, 15));

        Assert.Equal(MarkerMirrorStatus.Calibrating, first.Status);
        Assert.Equal(MarkerMirrorStatus.Calibrating, second.Status);
        Assert.Empty(firstRecognized.Markers);
        MirroredMarker marker = Assert.Single(confirmed.Markers);
        Assert.Equal(MarkerKind.Commander, marker.Kind);
        Assert.Equal(new MapPoint(1020, 990), marker.Position);
        Assert.InRange(marker.Confidence, 0.86, 1);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public async Task UpdateAsyncUsesInclusiveSixPixelConfirmationRadius(int movement, bool isConfirmed)
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        await UpdateWithFrameAsync(mirror, capture, time, State(1, 15), includeCommander: false);
        await UpdateWithFrameAsync(mirror, capture, time, State(2, 15), includeCommander: false);
        await UpdateWithFrameAsync(mirror, capture, time, State(3, 15), includeCommander: false);
        MarkerMirrorSnapshot first = await UpdateWithFrameAsync(
            mirror,
            capture,
            time,
            State(4, 15),
            commanderOffsetX: 20);
        MarkerMirrorSnapshot second = await UpdateWithFrameAsync(
            mirror,
            capture,
            time,
            State(5, 15),
            commanderOffsetX: 20 + movement);

        Assert.Empty(first.Markers);
        Assert.Equal(isConfirmed, second.Markers.Length == 1);
    }

    [Fact]
    public async Task UpdateAsyncClearsConfirmedMarkersAfterOneStaleFrame()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        await ConfirmCommanderAsync(mirror, capture, time, mapId: 15);
        capture.Enqueue(Frame(State(uiTick: 4, mapId: 15)));
        time.Advance(EnabledSettings.CaptureInterval);

        MarkerMirrorSnapshot stale = await mirror.UpdateAsync(
            State(uiTick: 5, mapId: 15),
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(MarkerMirrorStatus.Paused, stale.Status);
        Assert.Empty(stale.Markers);
    }

    [Fact]
    public async Task UpdateAsyncNeverPreservesConfirmedMarkersAcrossMapIds()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MarkerMirrorSnapshot ready = await ConfirmCommanderAsync(mirror, capture, time, mapId: 15);
        time.Advance(EnabledSettings.CaptureInterval);
        capture.Enqueue(Frame(State(uiTick: 5, mapId: 16)));

        MarkerMirrorSnapshot changed = await mirror.UpdateAsync(
            State(uiTick: 5, mapId: 16),
            EnabledSettings,
            CancellationToken.None);

        Assert.Single(ready.Markers);
        Assert.Equal(16, changed.MapId);
        Assert.Equal(MarkerMirrorStatus.Calibrating, changed.Status);
        Assert.Empty(changed.Markers);
    }

    [Fact]
    public async Task UpdateAsyncNeverPreservesCandidatesAcrossSameMapInstanceChange()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MumbleState oldInstance = State(uiTick: 1, mapId: 15, shardId: 7, instanceId: 10);
        for (uint tick = 1; tick <= 3; tick++)
        {
            await UpdateWithFrameAsync(
                mirror,
                capture,
                time,
                oldInstance with { UiTick = tick });
        }

        MumbleState newInstance = State(uiTick: 4, mapId: 15, shardId: 7, instanceId: 11);
        MarkerMirrorSnapshot changed = await UpdateWithFrameAsync(
            mirror,
            capture,
            time,
            newInstance);

        Assert.Equal(newInstance.LocationKey, changed.LocationKey);
        Assert.Equal(MarkerMirrorStatus.Calibrating, changed.Status);
        Assert.Empty(changed.Markers);
    }

    [Fact]
    public async Task CompetitiveMapFailsClosedWithoutMatchingMapMetadata()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MumbleState competitive = State(uiTick: 1, mapId: 15, mapType: 11);

        MarkerMirrorSnapshot snapshot = await mirror.UpdateAsync(
            competitive,
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(MarkerMirrorStatus.Paused, snapshot.Status);
        Assert.Empty(snapshot.Markers);
        Assert.Equal(0, capture.CaptureCount);
    }

    [Fact]
    public async Task CompetitiveMapUsesAvatarPositionConvertedByMatchingMetadata()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MumbleState competitive = State(uiTick: 1, mapId: 15, mapType: 11) with
        {
            AvatarPosition = Vector3.Zero,
            PlayerContinentX = 900_000,
            PlayerContinentY = 900_000
        };
        var metadata = new MapMetadata(
            15,
            "Competitive fixture",
            "Center",
            1,
            1,
            new MapRectangle(new MapPoint(-1000, -1000), new MapPoint(1000, 1000)),
            new MapRectangle(new MapPoint(10000, 20000), new MapPoint(12000, 22000)));

        MarkerMirrorSnapshot snapshot = default!;
        for (uint tick = 1; tick <= 4; tick++)
        {
            MumbleState current = competitive with { UiTick = tick };
            capture.Enqueue(Frame(current));
            snapshot = await mirror.UpdateAsync(
                current,
                EnabledSettings,
                CancellationToken.None,
                metadata);
            time.Advance(EnabledSettings.CaptureInterval);
        }

        MirroredMarker marker = Assert.Single(snapshot.Markers);
        Assert.Equal(new MapPoint(11020, 20990), marker.Position);
    }

    [Fact]
    public async Task UpdateAsyncDoesNotCaptureAgainBeforeConfiguredInterval()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        MumbleState firstState = State(uiTick: 1, mapId: 15);
        capture.Enqueue(Frame(firstState));
        MarkerMirrorSnapshot first = await mirror.UpdateAsync(
            firstState,
            EnabledSettings,
            CancellationToken.None);
        time.Advance(EnabledSettings.CaptureInterval - TimeSpan.FromMilliseconds(1));

        MarkerMirrorSnapshot throttled = await mirror.UpdateAsync(
            State(uiTick: 2, mapId: 15),
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(1, capture.CaptureCount);
        Assert.Equal(first, throttled);
    }

    [Fact]
    public async Task UpdateAsyncHonorsCancellationBeforeCapture()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => mirror.UpdateAsync(
                State(uiTick: 1, mapId: 15),
                EnabledSettings,
                cancellation.Token));

        Assert.Equal(0, capture.CaptureCount);
    }

    [Fact]
    public async Task InFlightCancellationDoesNotConsumeThrottleInterval()
    {
        var capture = new FakeMinimapCapture();
        var time = new ManualTimeProvider();
        using var mirror = new VisibleMarkerMirror(capture, time);
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.Enqueue(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return MinimapCaptureResult.Unavailable();
        });

        Task<MarkerMirrorSnapshot> cancelled = mirror.UpdateAsync(
            State(uiTick: 1, mapId: 15),
            EnabledSettings,
            cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(1));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        MumbleState retryState = State(uiTick: 2, mapId: 15);
        capture.Enqueue(Frame(retryState));
        await mirror.UpdateAsync(retryState, EnabledSettings, CancellationToken.None);

        Assert.Equal(2, capture.CaptureCount);
    }

    [Fact]
    public async Task DisconnectedMumbleReleasesTargetCaptureImmediately()
    {
        var capture = new FakeMinimapCapture();
        using var mirror = new VisibleMarkerMirror(capture, new ManualTimeProvider());

        await mirror.UpdateAsync(
            State(uiTick: 1, mapId: 15) with { IsConnected = false },
            EnabledSettings,
            CancellationToken.None);

        Assert.Equal(1, capture.ReleaseTargetCount);
        Assert.Equal(0, capture.CaptureCount);
    }

    [Fact]
    public void DisposeReleasesOwnedCaptureResources()
    {
        var capture = new FakeMinimapCapture();
        var mirror = new VisibleMarkerMirror(capture, new ManualTimeProvider());

        mirror.Dispose();

        Assert.True(capture.IsDisposed);
    }

    [Fact]
    public async Task WindowsCaptureReturnsUnavailableForAnUnrelatedForegroundWindow()
    {
        using var capture = new WindowsMinimapCapture();
        MumbleState unrelatedProcess = State(uiTick: 1, mapId: 15) with
        {
            ProcessId = uint.MaxValue
        };

        MinimapCaptureResult result = await capture.CaptureAsync(
            unrelatedProcess,
            CancellationToken.None);

        Assert.Equal(MinimapCaptureStatus.Unavailable, result.Status);
        Assert.Null(result.Frame);
    }

    [Fact]
    public void ForegroundPolicyAllowsCitadelControlsWhileKeepingCaptureBoundToGuildWars2()
    {
        const uint guildWars2ProcessId = 6000;
        const uint citadelProcessId = 4708;

        Assert.True(ForegroundCapturePolicy.CanCapture(
            foregroundProcessId: citadelProcessId,
            guildWars2ProcessId,
            citadelProcessId));
        Assert.True(ForegroundCapturePolicy.CanCapture(
            foregroundProcessId: guildWars2ProcessId,
            guildWars2ProcessId,
            citadelProcessId));
        Assert.False(ForegroundCapturePolicy.CanCapture(
            foregroundProcessId: 9000,
            guildWars2ProcessId,
            citadelProcessId));
    }

    private static async Task<MarkerMirrorSnapshot> ConfirmCommanderAsync(
        VisibleMarkerMirror mirror,
        FakeMinimapCapture capture,
        ManualTimeProvider time,
        int mapId)
    {
        MarkerMirrorSnapshot snapshot = default!;
        for (uint uiTick = 1; uiTick <= 4; uiTick++)
        {
            snapshot = await UpdateWithFrameAsync(
                mirror,
                capture,
                time,
                State(uiTick, mapId));
        }

        return snapshot;
    }

    private static async Task<MarkerMirrorSnapshot> UpdateWithFrameAsync(
        VisibleMarkerMirror mirror,
        FakeMinimapCapture capture,
        ManualTimeProvider time,
        MumbleState state,
        bool includeCommander = true,
        int commanderOffsetX = 20)
    {
        capture.Enqueue(Frame(state, includeCommander: includeCommander, commanderOffsetX: commanderOffsetX));
        MarkerMirrorSnapshot snapshot = await mirror.UpdateAsync(
            state,
            EnabledSettings,
            CancellationToken.None);
        time.Advance(EnabledSettings.CaptureInterval);
        return snapshot;
    }

    private static PixelFrame Frame(
        MumbleState state,
        bool includeCommander = true,
        int commanderOffsetX = 20,
        int? frameWidth = null)
    {
        var client = new PixelRect(100, 200, 640, 480);
        int width = frameWidth ?? state.CompassWidth;
        int height = state.CompassHeight;
        var pixels = new uint[checked(width * height)];
        Array.Fill(pixels, Terrain);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (x < 2 || y < 2 || x >= width - 2 || y >= height - 2)
                {
                    pixels[(y * width) + x] = Boundary;
                }
            }
        }

        int centerX = width / 2;
        int centerY = height / 2;
        for (int offset = -4; offset <= 4; offset++)
        {
            SetPixel(pixels, width, height, centerX + offset, centerY, PlayerMarker);
            SetPixel(pixels, width, height, centerX, centerY + offset, PlayerMarker);
        }

        if (includeCommander)
        {
            DrawDiamond(
                pixels,
                width,
                height,
                centerX + commanderOffsetX,
                centerY - 10,
                radius: 4,
                CommanderPink);
        }

        return new PixelFrame(width, height, pixels, client, state);
    }

    private static void DrawDiamond(
        uint[] pixels,
        int width,
        int height,
        int centerX,
        int centerY,
        int radius,
        uint color)
    {
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if (Math.Abs(x) + Math.Abs(y) <= radius)
                {
                    SetPixel(pixels, width, height, centerX + x, centerY + y, color);
                }
            }
        }
    }

    private static void SetPixel(
        uint[] pixels,
        int width,
        int height,
        int x,
        int y,
        uint color)
    {
        if ((uint)x < width && (uint)y < height)
        {
            pixels[(y * width) + x] = color;
        }
    }

    private static MumbleState State(
        uint uiTick,
        int mapId,
        uint shardId = 7,
        uint instanceId = 10,
        uint mapType = 5) =>
        new(
            IsConnected: true,
            UiTick: uiTick,
            MapId: mapId,
            AvatarPosition: Vector3.Zero,
            AvatarFront: Vector3.UnitZ,
            UiState: 16,
            CompassWidth: 120,
            CompassHeight: 100,
            CompassRotation: 0,
            PlayerContinentX: 1000,
            PlayerContinentY: 1000,
            MapScale: 1,
            ProcessId: 1234,
            MapType: mapType,
            ShardId: shardId,
            InstanceId: instanceId);

    private sealed class FakeMinimapCapture : IMinimapCapture
    {
        private readonly Queue<Func<MumbleState, CancellationToken, Task<MinimapCaptureResult>>> _results = new();

        public int CaptureCount { get; private set; }
        public int ReleaseTargetCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public void Enqueue(PixelFrame frame) =>
            Enqueue(MinimapCaptureResult.Captured(frame));

        public void Enqueue(MinimapCaptureResult result) =>
            _results.Enqueue((_, _) => Task.FromResult(result));

        public void Enqueue(
            Func<MumbleState, CancellationToken, Task<MinimapCaptureResult>> capture) =>
            _results.Enqueue(capture);

        public Task<MinimapCaptureResult> CaptureAsync(
            MumbleState state,
            CancellationToken token)
        {
            CaptureCount++;
            return _results.Dequeue()(state, token);
        }

        public void ReleaseTarget() => ReleaseTargetCount++;

        public void Dispose() => IsDisposed = true;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
