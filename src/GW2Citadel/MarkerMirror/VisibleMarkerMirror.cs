using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using GW2Citadel.Core;
using GW2Citadel.Map;

namespace GW2Citadel.MarkerMirror;

public enum MarkerMirrorStatus
{
    Ready,
    Calibrating,
    Paused,
    Unavailable
}

public readonly record struct MirroredMarker(
    MarkerKind Kind,
    MapPoint Position,
    double Confidence);

public sealed record MarkerMirrorSnapshot
{
    public MarkerMirrorSnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        int mapId,
        ImmutableArray<MirroredMarker> markers)
    {
        Status = status;
        Timestamp = timestamp;
        MapId = mapId;
        Markers = markers.IsDefault ? ImmutableArray<MirroredMarker>.Empty : markers;
    }

    public MarkerMirrorStatus Status { get; }
    public DateTimeOffset Timestamp { get; }
    public int MapId { get; }
    public ImmutableArray<MirroredMarker> Markers { get; }
}

public sealed class VisibleMarkerMirror : IDisposable
{
    private const double ConfirmationRadius = 6;
    private const double ConfirmationRadiusSquared = ConfirmationRadius * ConfirmationRadius;

    private readonly IMinimapCapture _capture;
    private readonly TimeProvider _timeProvider;
    private readonly MarkerRecognizer _recognizer;
    private readonly MarkerCoordinateMapper _coordinateMapper;
    private readonly SemaphoreSlim _updateGate = new(1, 1);

    private MinimapCalibration _calibration;
    private IReadOnlyList<RecognizedMarker> _previousCandidates = Array.Empty<RecognizedMarker>();
    private MarkerMirrorSnapshot _snapshot;
    private DateTimeOffset? _lastCaptureAt;
    private int? _mapId;
    private bool _disposed;

    public VisibleMarkerMirror(
        IMinimapCapture capture,
        TimeProvider? timeProvider = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _recognizer = new MarkerRecognizer();
        _calibration = new MinimapCalibration();
        _coordinateMapper = new MarkerCoordinateMapper();
        _snapshot = EmptySnapshot(MarkerMirrorStatus.Paused, _timeProvider.GetUtcNow(), 0);
    }

    public async Task<MarkerMirrorSnapshot> UpdateAsync(
        MumbleState state,
        VisibleMarkerSettings settings,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(settings);
        token.ThrowIfCancellationRequested();

        await _updateGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (!settings.Enabled || !state.IsConnected)
            {
                ResetTracking();
                _mapId = state.MapId;
                _lastCaptureAt = null;
                return SetEmptySnapshot(MarkerMirrorStatus.Paused, now, state.MapId);
            }

            bool mapChanged = _mapId != state.MapId;
            if (mapChanged)
            {
                ResetTracking();
                _mapId = state.MapId;
                _lastCaptureAt = null;
                _snapshot = EmptySnapshot(MarkerMirrorStatus.Calibrating, now, state.MapId);
            }

            if (!mapChanged &&
                _lastCaptureAt is { } lastCaptureAt &&
                now >= lastCaptureAt &&
                now - lastCaptureAt < settings.CaptureInterval)
            {
                return _snapshot;
            }

            _lastCaptureAt = now;
            MinimapCaptureResult capture = await _capture.CaptureAsync(state, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            if (capture.Status != MinimapCaptureStatus.Captured || capture.Frame is null)
            {
                ResetTracking();
                MarkerMirrorStatus status = capture.Status switch
                {
                    MinimapCaptureStatus.Minimized => MarkerMirrorStatus.Paused,
                    MinimapCaptureStatus.InvalidGeometry => MarkerMirrorStatus.Calibrating,
                    _ => MarkerMirrorStatus.Unavailable
                };
                return SetEmptySnapshot(status, now, state.MapId);
            }

            PixelFrame frame = capture.Frame;
            if (!frame.State.IsConnected ||
                frame.State.MapId != state.MapId ||
                frame.State.UiTick != state.UiTick)
            {
                ResetTracking();
                return SetEmptySnapshot(MarkerMirrorStatus.Paused, now, state.MapId);
            }

            PixelRect candidate = MinimapGeometry.Locate(frame.ClientRectangle, frame.State);
            CalibrationResult calibration = _calibration.Validate(frame, candidate);
            if (!calibration.IsValid)
            {
                _previousCandidates = Array.Empty<RecognizedMarker>();
                return SetEmptySnapshot(MarkerMirrorStatus.Calibrating, now, state.MapId);
            }

            IReadOnlyList<RecognizedMarker> recognized = _recognizer.Recognize(frame, settings);
            ImmutableArray<MirroredMarker> confirmed = ConfirmAndMap(recognized, frame);
            _snapshot = new MarkerMirrorSnapshot(
                MarkerMirrorStatus.Ready,
                now,
                state.MapId,
                confirmed);
            return _snapshot;
        }
        finally
        {
            _updateGate.Release();
        }
    }

    public void Clear()
    {
        _updateGate.Wait();
        try
        {
            ThrowIfDisposed();
            ResetTracking();
            _mapId = null;
            _lastCaptureAt = null;
            _snapshot = EmptySnapshot(
                MarkerMirrorStatus.Paused,
                _timeProvider.GetUtcNow(),
                0);
        }
        finally
        {
            _updateGate.Release();
        }
    }

    public void Dispose()
    {
        _updateGate.Wait();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ResetTracking();
            _lastCaptureAt = null;
            _capture.Dispose();
        }
        finally
        {
            _updateGate.Release();
        }
    }

    private ImmutableArray<MirroredMarker> ConfirmAndMap(
        IReadOnlyList<RecognizedMarker> current,
        PixelFrame frame)
    {
        bool[] matchedPrevious = new bool[_previousCandidates.Count];
        var confirmed = ImmutableArray.CreateBuilder<MirroredMarker>();

        foreach (RecognizedMarker marker in current)
        {
            int matchIndex = FindClosestMatch(marker, matchedPrevious);
            if (matchIndex < 0)
            {
                continue;
            }

            matchedPrevious[matchIndex] = true;
            ScreenPoint offset = new(
                marker.Center.X - (frame.Width / 2d),
                marker.Center.Y - (frame.Height / 2d));
            MapPoint position = _coordinateMapper.ToContinent(
                new MapPoint(frame.State.PlayerContinentX, frame.State.PlayerContinentY),
                offset,
                frame.State.CompassRotation,
                frame.State.MapScale);
            if (position.IsValid)
            {
                confirmed.Add(new MirroredMarker(marker.Kind, position, marker.Confidence));
            }
        }

        _previousCandidates = CopyCandidates(current);
        return confirmed.ToImmutable();
    }

    private int FindClosestMatch(RecognizedMarker marker, bool[] matchedPrevious)
    {
        int bestIndex = -1;
        double bestDistanceSquared = double.MaxValue;
        for (int index = 0; index < _previousCandidates.Count; index++)
        {
            RecognizedMarker previous = _previousCandidates[index];
            if (matchedPrevious[index] || previous.Kind != marker.Kind)
            {
                continue;
            }

            double deltaX = previous.Center.X - marker.Center.X;
            double deltaY = previous.Center.Y - marker.Center.Y;
            double distanceSquared = (deltaX * deltaX) + (deltaY * deltaY);
            if (distanceSquared <= ConfirmationRadiusSquared && distanceSquared < bestDistanceSquared)
            {
                bestIndex = index;
                bestDistanceSquared = distanceSquared;
            }
        }

        return bestIndex;
    }

    private static IReadOnlyList<RecognizedMarker> CopyCandidates(
        IReadOnlyList<RecognizedMarker> candidates)
    {
        if (candidates.Count == 0)
        {
            return Array.Empty<RecognizedMarker>();
        }

        var copy = new RecognizedMarker[candidates.Count];
        for (int index = 0; index < candidates.Count; index++)
        {
            copy[index] = candidates[index];
        }

        return copy;
    }

    private void ResetTracking()
    {
        _calibration = new MinimapCalibration();
        _previousCandidates = Array.Empty<RecognizedMarker>();
    }

    private MarkerMirrorSnapshot SetEmptySnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        int mapId)
    {
        _snapshot = EmptySnapshot(status, timestamp, mapId);
        return _snapshot;
    }

    private static MarkerMirrorSnapshot EmptySnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        int mapId) =>
        new(status, timestamp, mapId, ImmutableArray<MirroredMarker>.Empty);

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);
}
