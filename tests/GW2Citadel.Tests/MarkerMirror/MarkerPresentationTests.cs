using System.Collections.Immutable;
using GW2Citadel.Core;
using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;
using Xunit;

namespace GW2Citadel.Tests.MarkerMirror;

public sealed class MarkerPresentationTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SelfCommanderPolicyUsesMumbleIdentityAndCommanderLayer()
    {
        var commander = new MumbleState(true, 1, 15, default, default, IsCommander: true);

        Assert.True(SelfCommanderPresentationPolicy.ShouldShow(
            commander,
            new VisibleMarkerSettings(Enabled: true, Commanders: true)));
        Assert.False(SelfCommanderPresentationPolicy.ShouldShow(
            commander,
            new VisibleMarkerSettings(Enabled: true, Commanders: false)));
        Assert.False(SelfCommanderPresentationPolicy.ShouldShow(
            commander with { IsConnected = false },
            new VisibleMarkerSettings(Enabled: true, Commanders: true)));
    }

    [Theory]
    [InlineData(MarkerKind.Commander, "#FF36C9")]
    [InlineData(MarkerKind.PartyAndSquad, "#28E8A2")]
    [InlineData(MarkerKind.Mentor, "#FFC12B")]
    [InlineData(MarkerKind.SquadMarker, "#3F78FF")]
    public void ReadyFriendlyMarkersUseVisibleColorsAndApproximateTooltip(
        MarkerKind kind,
        string expectedColor)
    {
        MarkerMirrorSnapshot snapshot = Snapshot(
            MarkerMirrorStatus.Ready,
            Now,
            new MirroredMarker(kind, new MapPoint(1200, 2400), 0.94));

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            new VisibleMarkerSettings(Enabled: true),
            Now);

        VisibleMarkerPresentationItem item = Assert.Single(presentation.Markers);
        Assert.Equal(expectedColor, item.ColorHex);
        Assert.Contains("VISIBLE / APPROXIMATE", item.Tooltip, StringComparison.Ordinal);
        Assert.Equal("READY", presentation.StatusText);
    }

    [Theory]
    [InlineData(MarkerKind.Commander)]
    [InlineData(MarkerKind.PartyAndSquad)]
    [InlineData(MarkerKind.Mentor)]
    [InlineData(MarkerKind.SquadMarker)]
    public void MarkerKindsHiddenInSettingsProduceNoPresentationItem(MarkerKind hiddenKind)
    {
        MarkerMirrorSnapshot snapshot = Snapshot(
            MarkerMirrorStatus.Ready,
            Now,
            new MirroredMarker(MarkerKind.Commander, new MapPoint(100, 100), 0.9),
            new MirroredMarker(MarkerKind.PartyAndSquad, new MapPoint(200, 200), 0.9),
            new MirroredMarker(MarkerKind.Mentor, new MapPoint(300, 300), 0.9),
            new MirroredMarker(MarkerKind.SquadMarker, new MapPoint(400, 400), 0.9));
        VisibleMarkerSettings settings = hiddenKind switch
        {
            MarkerKind.Commander => new(Enabled: true, Commanders: false),
            MarkerKind.PartyAndSquad => new(Enabled: true, PartyAndSquad: false),
            MarkerKind.Mentor => new(Enabled: true, Mentors: false),
            MarkerKind.SquadMarker => new(Enabled: true, SquadMarkers: false),
            _ => throw new ArgumentOutOfRangeException(nameof(hiddenKind))
        };

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            settings,
            Now);

        Assert.DoesNotContain(presentation.Markers, marker => marker.Kind == hiddenKind);
        Assert.Equal(3, presentation.Markers.Length);
    }

    [Theory]
    [InlineData(MarkerMirrorStatus.Calibrating, "CALIBRATING")]
    [InlineData(MarkerMirrorStatus.Paused, "PAUSED")]
    [InlineData(MarkerMirrorStatus.Unavailable, "UNAVAILABLE")]
    public void NonReadySnapshotClearsPresentation(
        MarkerMirrorStatus status,
        string expectedStatus)
    {
        MarkerMirrorSnapshot snapshot = Snapshot(
            status,
            Now,
            new MirroredMarker(MarkerKind.Commander, new MapPoint(100, 100), 0.9));

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            new VisibleMarkerSettings(Enabled: true),
            Now);

        Assert.Empty(presentation.Markers);
        Assert.Equal(expectedStatus, presentation.StatusText);
    }

    [Fact]
    public void StaleReadySnapshotClearsPresentationAndPausesStatus()
    {
        MarkerMirrorSnapshot snapshot = Snapshot(
            MarkerMirrorStatus.Ready,
            Now.Subtract(TimeSpan.FromMilliseconds(1001)),
            new MirroredMarker(MarkerKind.Commander, new MapPoint(100, 100), 0.9));

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            new VisibleMarkerSettings(Enabled: true),
            Now);

        Assert.Empty(presentation.Markers);
        Assert.Equal("PAUSED", presentation.StatusText);
    }

    [Fact]
    public void DisabledMasterToggleClearsReadySnapshot()
    {
        MarkerMirrorSnapshot snapshot = Snapshot(
            MarkerMirrorStatus.Ready,
            Now,
            new MirroredMarker(MarkerKind.Commander, new MapPoint(100, 100), 0.9));

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            new VisibleMarkerSettings(),
            Now);

        Assert.Empty(presentation.Markers);
        Assert.Equal("PAUSED", presentation.StatusText);
    }

    [Fact]
    public void ReadySnapshotFromPriorLocationIsRejected()
    {
        var prior = new MumbleLocationKey(100, 15, 7, 10);
        var current = new MumbleLocationKey(100, 15, 7, 11);
        var snapshot = new MarkerMirrorSnapshot(
            MarkerMirrorStatus.Ready,
            Now,
            prior,
            ImmutableArray.Create(
                new MirroredMarker(MarkerKind.Commander, new MapPoint(100, 100), 0.9)));

        VisibleMarkerPresentation presentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            new VisibleMarkerSettings(Enabled: true),
            Now,
            current);

        Assert.Empty(presentation.Markers);
        Assert.Equal("PAUSED", presentation.StatusText);
        Assert.Equal(current, presentation.LocationKey);
    }

    [Fact]
    public void PresentationGenerationRejectsQueuedResultAfterNewerLocationOrStop()
    {
        var gate = new MarkerPresentationGate();
        var firstLocation = new MumbleLocationKey(100, 15, 7, 10);
        var secondLocation = firstLocation with { InstanceId = 11 };

        long first = gate.Begin(firstLocation);
        long second = gate.Begin(secondLocation);

        Assert.False(gate.IsCurrent(first, firstLocation));
        Assert.False(gate.IsCurrent(second, firstLocation));
        Assert.True(gate.IsCurrent(second, secondLocation));

        gate.Invalidate();

        Assert.False(gate.IsCurrent(second, secondLocation));
    }

    [Fact]
    public void DiagnosticConfirmationNamesExactDestinationAndPrivacyBoundary()
    {
        const string destination = @"C:\Users\Player\AppData\Local\GW2Citadel\Diagnostics\visible-minimap.png";

        string confirmation = VisibleMarkerDiagnosticPolicy.ConfirmationText(destination);

        Assert.Contains(destination, confirmation, StringComparison.Ordinal);
        Assert.Contains("No full-screen image", confirmation, StringComparison.Ordinal);
        Assert.Contains("chat", confirmation, StringComparison.Ordinal);
        Assert.Contains("account name", confirmation, StringComparison.Ordinal);
        Assert.Contains("API key", confirmation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiagnosticCloseDuringConfirmationPreventsCaptureFromStarting()
    {
        using var session = new VisibleMarkerDiagnosticSession();
        Task? close = null;
        bool captureStarted = false;

        Task request = session.RunAsync(
            confirm: () =>
            {
                close = session.StopAsync();
                close.GetAwaiter().GetResult();
                session.Dispose();
                return true;
            },
            capture: _ =>
            {
                captureStarted = true;
                return Task.CompletedTask;
            });

        await request;
        Assert.NotNull(close);

        Assert.False(captureStarted);
    }

    [Fact]
    public async Task OverlappingDiagnosticRequestsShareOneCaptureAndCloseAwaitsIt()
    {
        using var session = new VisibleMarkerDiagnosticSession();
        var captureStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        int confirmations = 0;
        int captures = 0;

        Task first = session.RunAsync(
            confirm: () =>
            {
                confirmations++;
                return true;
            },
            capture: async token =>
            {
                captures++;
                captureStarted.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));

        Task second = session.RunAsync(
            confirm: () =>
            {
                confirmations++;
                return true;
            },
            capture: _ =>
            {
                captures++;
                return Task.CompletedTask;
            });

        Assert.Same(first, second);
        await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(1));
        await Task.WhenAll(first, second);

        Assert.Equal(1, confirmations);
        Assert.Equal(1, captures);
    }

    private static MarkerMirrorSnapshot Snapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        params MirroredMarker[] markers) =>
        new(status, timestamp, mapId: 15, markers.ToImmutableArray());
}
