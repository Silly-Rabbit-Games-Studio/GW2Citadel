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
        : this(status, timestamp, new MumbleLocationKey(0, mapId, 0, 0), markers)
    {
    }

    public MarkerMirrorSnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        MumbleLocationKey locationKey,
        ImmutableArray<MirroredMarker> markers)
    {
        Status = status;
        Timestamp = timestamp;
        LocationKey = locationKey;
        Markers = markers.IsDefault ? ImmutableArray<MirroredMarker>.Empty : markers;
    }

    public MarkerMirrorStatus Status { get; }
    public DateTimeOffset Timestamp { get; }
    public MumbleLocationKey LocationKey { get; }
    public int MapId => LocationKey.MapId;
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
    private MumbleLocationKey? _locationKey;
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
        CancellationToken token,
        MapMetadata? mapMetadata = null)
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
                _capture.ReleaseTarget();
                _locationKey = state.LocationKey;
                _lastCaptureAt = null;
                return SetEmptySnapshot(MarkerMirrorStatus.Paused, now, state.LocationKey);
            }

            bool locationChanged = _locationKey != state.LocationKey;
            if (locationChanged)
            {
                ResetTracking();
                _locationKey = state.LocationKey;
                _lastCaptureAt = null;
                _snapshot = EmptySnapshot(MarkerMirrorStatus.Calibrating, now, state.LocationKey);
            }

            MapPoint playerAnchor = MarkerAnchorResolver.Resolve(state, mapMetadata);
            if (!playerAnchor.IsValid)
            {
                ResetTracking();
                _capture.ReleaseTarget();
                _lastCaptureAt = null;
                return SetEmptySnapshot(MarkerMirrorStatus.Paused, now, state.LocationKey);
            }

            if (!locationChanged &&
                _lastCaptureAt is { } lastCaptureAt &&
                now >= lastCaptureAt &&
                now - lastCaptureAt < settings.CaptureInterval)
            {
                return _snapshot;
            }

            MinimapCaptureResult capture = await _capture.CaptureAsync(state, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            _lastCaptureAt = now;

            if (capture.Status != MinimapCaptureStatus.Captured || capture.Frame is null)
            {
                ResetTracking();
                MarkerMirrorStatus status = capture.Status switch
                {
                    MinimapCaptureStatus.Minimized => MarkerMirrorStatus.Paused,
                    MinimapCaptureStatus.InvalidGeometry => MarkerMirrorStatus.Calibrating,
                    _ => MarkerMirrorStatus.Unavailable
                };
                return SetEmptySnapshot(status, now, state.LocationKey);
            }

            PixelFrame frame = capture.Frame;
            if (!frame.State.IsConnected ||
                frame.State.LocationKey != state.LocationKey ||
                frame.State.UiTick != state.UiTick)
            {
                ResetTracking();
                return SetEmptySnapshot(MarkerMirrorStatus.Paused, now, state.LocationKey);
            }

            PixelRect candidate = MinimapGeometry.Locate(frame.ClientRectangle, frame.State);
            CalibrationResult calibration = _calibration.Validate(frame, candidate);
            if (!calibration.IsValid)
            {
                _previousCandidates = Array.Empty<RecognizedMarker>();
                return SetEmptySnapshot(MarkerMirrorStatus.Calibrating, now, state.LocationKey);
            }

            MapMode mode = mapMetadata is null ? MapMode.Pve : MapModeClassifier.Classify(mapMetadata);
            IReadOnlyList<RecognizedMarker> recognized = _recognizer.Recognize(frame, settings, mode);
            ImmutableArray<MirroredMarker> confirmed = ConfirmAndMap(recognized, frame, playerAnchor);
            _snapshot = new MarkerMirrorSnapshot(
                MarkerMirrorStatus.Ready,
                now,
                state.LocationKey,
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
            _capture.ReleaseTarget();
            _locationKey = null;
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
        PixelFrame frame,
        MapPoint playerAnchor)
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
                playerAnchor,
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
        MumbleLocationKey locationKey)
    {
        _snapshot = EmptySnapshot(status, timestamp, locationKey);
        return _snapshot;
    }

    private static MarkerMirrorSnapshot EmptySnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        int mapId) =>
        EmptySnapshot(status, timestamp, new MumbleLocationKey(0, mapId, 0, 0));

    private static MarkerMirrorSnapshot EmptySnapshot(
        MarkerMirrorStatus status,
        DateTimeOffset timestamp,
        MumbleLocationKey locationKey) =>
        new(status, timestamp, locationKey, ImmutableArray<MirroredMarker>.Empty);

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);
}
