using System;
using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public enum CalibrationStatus
{
    Calibrating,
    Ready
}

public readonly record struct CalibrationResult(
    CalibrationStatus Status,
    PixelRect Rectangle,
    double Confidence)
{
    public bool IsValid => Status == CalibrationStatus.Ready && Rectangle.IsValid;
}

public sealed class PixelFrame
{
    public PixelFrame(
        int width,
        int height,
        ReadOnlyMemory<uint> pixels,
        PixelRect clientRectangle,
        MumbleState state)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (pixels.Length != checked(width * height))
        {
            throw new ArgumentException("The pixel buffer must contain exactly width times height pixels.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
        ClientRectangle = clientRectangle;
        State = state;
    }

    public int Width { get; }
    public int Height { get; }
    // Pixels use packed 0xAARRGGBB values, matching a little-endian 32-bit BGRA DIB.
    public ReadOnlyMemory<uint> Pixels { get; }
    public PixelRect ClientRectangle { get; }
    public MumbleState State { get; }

    public uint GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        return Pixels.Span[(y * Width) + x];
    }
}

public sealed class MinimapCalibration
{
    private const int RequiredStableFrames = 3;
    private const int BoundarySampleCountPerEdge = 32;
    private const int ColorTolerance = 12;
    private const double MinimumBoundaryContrast = 20;
    private const double MinimumCenterContrast = 20;
    private const double MinimumBoundarySimilarity = 0.9;

    private CalibrationSignature? _lastSignature;
    private PixelRect _lastCandidate;
    private uint[]? _boundarySamples;
    private int _stableFrameCount;

    public CalibrationResult Validate(PixelFrame frame, PixelRect candidate)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var signature = new CalibrationSignature(
            frame.ClientRectangle,
            frame.State.CompassWidth,
            frame.State.CompassHeight,
            frame.State.IsCompassTopRight,
            frame.State.MapId);

        if (_lastSignature != signature || _lastCandidate != candidate)
        {
            Reset(signature, candidate);
        }

        PixelRect expected = MinimapGeometry.Locate(frame.ClientRectangle, frame.State);
        if (!candidate.IsValid ||
            candidate != expected ||
            frame.Width != candidate.Width ||
            frame.Height != candidate.Height)
        {
            ClearVisualStability();
            return Calibrating();
        }

        FrameStructure structure = InspectStructure(frame);
        if (!structure.IsValid)
        {
            ClearVisualStability();
            return Calibrating();
        }

        uint[] currentBoundary = SampleBoundary(frame);
        double similarity = _boundarySamples is null
            ? 1
            : BoundarySimilarity(_boundarySamples, currentBoundary);

        if (_boundarySamples is null || similarity < MinimumBoundarySimilarity)
        {
            _boundarySamples = currentBoundary;
            _stableFrameCount = 1;
            similarity = 1;
        }
        else
        {
            _stableFrameCount = Math.Min(RequiredStableFrames, _stableFrameCount + 1);
        }

        double confidence = Math.Clamp(
            Math.Min(structure.Confidence, similarity) *
            Math.Min(1d, _stableFrameCount / (double)RequiredStableFrames),
            0,
            1);

        return _stableFrameCount >= RequiredStableFrames
            ? new CalibrationResult(CalibrationStatus.Ready, candidate, confidence)
            : new CalibrationResult(CalibrationStatus.Calibrating, default, confidence);
    }

    private void Reset(CalibrationSignature signature, PixelRect candidate)
    {
        _lastSignature = signature;
        _lastCandidate = candidate;
        ClearVisualStability();
    }

    private void ClearVisualStability()
    {
        _boundarySamples = null;
        _stableFrameCount = 0;
    }

    private static CalibrationResult Calibrating() =>
        new(CalibrationStatus.Calibrating, default, 0);

    private static FrameStructure InspectStructure(PixelFrame frame)
    {
        int inset = Math.Clamp(Math.Min(frame.Width, frame.Height) / 40, 3, 8);
        double boundaryLuminance = MeanBoundaryLuminance(frame, 0);
        double innerLuminance = MeanBoundaryLuminance(frame, inset);
        double boundaryContrast = innerLuminance - boundaryLuminance;

        int centerX = frame.Width / 2;
        int centerY = frame.Height / 2;
        double centerLuminance = MeanSquareLuminance(frame, centerX, centerY, 4);
        double centerSurroundLuminance = MeanSquareRingLuminance(frame, centerX, centerY, 8, 12);
        double centerContrast = Math.Abs(centerLuminance - centerSurroundLuminance);

        if (boundaryContrast < MinimumBoundaryContrast || centerContrast < MinimumCenterContrast)
        {
            return default;
        }

        double boundaryScore = VisualConfidence(boundaryContrast, MinimumBoundaryContrast);
        double centerScore = VisualConfidence(centerContrast, MinimumCenterContrast);
        return new FrameStructure(true, Math.Min(boundaryScore, centerScore));
    }

    private static double VisualConfidence(double contrast, double minimumContrast) =>
        0.8 + (0.2 * Math.Min(1, (contrast - minimumContrast) / minimumContrast));

    private static double MeanBoundaryLuminance(PixelFrame frame, int inset)
    {
        int left = inset;
        int top = inset;
        int right = frame.Width - 1 - inset;
        int bottom = frame.Height - 1 - inset;
        double total = 0;
        int count = 0;

        for (int sample = 0; sample < BoundarySampleCountPerEdge; sample++)
        {
            int x = Interpolate(left, right, sample);
            int y = Interpolate(top, bottom, sample);
            total += Luminance(frame.GetPixel(x, top));
            total += Luminance(frame.GetPixel(x, bottom));
            total += Luminance(frame.GetPixel(left, y));
            total += Luminance(frame.GetPixel(right, y));
            count += 4;
        }

        return total / count;
    }

    private static double MeanSquareLuminance(PixelFrame frame, int centerX, int centerY, int radius)
    {
        double total = 0;
        int count = 0;
        for (int y = centerY - radius; y <= centerY + radius; y++)
        {
            for (int x = centerX - radius; x <= centerX + radius; x++)
            {
                total += Luminance(frame.GetPixel(x, y));
                count++;
            }
        }

        return total / count;
    }

    private static double MeanSquareRingLuminance(
        PixelFrame frame,
        int centerX,
        int centerY,
        int innerRadius,
        int outerRadius)
    {
        double total = 0;
        int count = 0;
        for (int y = centerY - outerRadius; y <= centerY + outerRadius; y++)
        {
            for (int x = centerX - outerRadius; x <= centerX + outerRadius; x++)
            {
                int distance = Math.Max(Math.Abs(x - centerX), Math.Abs(y - centerY));
                if (distance >= innerRadius)
                {
                    total += Luminance(frame.GetPixel(x, y));
                    count++;
                }
            }
        }

        return total / count;
    }

    private static uint[] SampleBoundary(PixelFrame frame)
    {
        var samples = new uint[BoundarySampleCountPerEdge * 4];
        for (int sample = 0; sample < BoundarySampleCountPerEdge; sample++)
        {
            int x = Interpolate(0, frame.Width - 1, sample);
            int y = Interpolate(0, frame.Height - 1, sample);
            int offset = sample * 4;
            samples[offset] = frame.GetPixel(x, 0);
            samples[offset + 1] = frame.GetPixel(x, frame.Height - 1);
            samples[offset + 2] = frame.GetPixel(0, y);
            samples[offset + 3] = frame.GetPixel(frame.Width - 1, y);
        }

        return samples;
    }

    private static double BoundarySimilarity(uint[] previous, uint[] current)
    {
        if (previous.Length != current.Length)
        {
            return 0;
        }

        int matches = 0;
        for (int index = 0; index < previous.Length; index++)
        {
            if (ColorsAreClose(previous[index], current[index]))
            {
                matches++;
            }
        }

        return matches / (double)previous.Length;
    }

    private static bool ColorsAreClose(uint left, uint right) =>
        Math.Abs(Red(left) - Red(right)) <= ColorTolerance &&
        Math.Abs(Green(left) - Green(right)) <= ColorTolerance &&
        Math.Abs(Blue(left) - Blue(right)) <= ColorTolerance;

    private static int Interpolate(int start, int end, int sample) =>
        start + ((end - start) * sample / (BoundarySampleCountPerEdge - 1));

    private static double Luminance(uint color) =>
        (0.2126 * Red(color)) + (0.7152 * Green(color)) + (0.0722 * Blue(color));

    private static int Red(uint color) => (int)((color >> 16) & 0xff);
    private static int Green(uint color) => (int)((color >> 8) & 0xff);
    private static int Blue(uint color) => (int)(color & 0xff);

    private readonly record struct CalibrationSignature(
        PixelRect ClientRectangle,
        ushort CompassWidth,
        ushort CompassHeight,
        bool IsCompassTopRight,
        int MapId);

    private readonly record struct FrameStructure(bool IsValid, double Confidence);
}
