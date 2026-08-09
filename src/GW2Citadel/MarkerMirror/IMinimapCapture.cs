using System;
using System.Threading;
using System.Threading.Tasks;
using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public enum MinimapCaptureStatus
{
    Captured,
    Minimized,
    InvalidGeometry,
    Unavailable
}

public readonly record struct MinimapCaptureResult(
    MinimapCaptureStatus Status,
    PixelFrame? Frame)
{
    public static MinimapCaptureResult Captured(PixelFrame frame) =>
        new(MinimapCaptureStatus.Captured, frame ?? throw new ArgumentNullException(nameof(frame)));

    public static MinimapCaptureResult Minimized() =>
        new(MinimapCaptureStatus.Minimized, null);

    public static MinimapCaptureResult InvalidGeometry() =>
        new(MinimapCaptureStatus.InvalidGeometry, null);

    public static MinimapCaptureResult Unavailable() =>
        new(MinimapCaptureStatus.Unavailable, null);
}

public interface IMinimapCapture : IDisposable
{
    Task<MinimapCaptureResult> CaptureAsync(
        MumbleState state,
        CancellationToken token);

    void ReleaseTarget();
}
