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
    private const double MinimumMarkerPixelContrast = 30;
    private const double MinimumBoundarySimilarity = 0.9;
    private const int MarkerSearchRadius = 12;
    private const int MinimumMarkerArea = 7;
    private const int MaximumMarkerArea = 80;
    private const int MinimumMarkerSpan = 5;
    private const int MaximumMarkerSpan = 15;
    private const double MaximumMarkerAspectRatio = 2;
    private const double MinimumMarkerFill = 0.12;
    private const double MaximumMarkerFill = 0.75;
    private const double MaximumMarkerCenterOffset = 2.5;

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
        FrameStructure centeredMarker = InspectCenteredMarker(frame);

        if (boundaryContrast < MinimumBoundaryContrast || !centeredMarker.IsValid)
        {
            return default;
        }

        double boundaryScore = VisualConfidence(boundaryContrast, MinimumBoundaryContrast);
        return new FrameStructure(true, Math.Min(boundaryScore, centeredMarker.Confidence));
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

    private static FrameStructure InspectCenteredMarker(PixelFrame frame)
    {
        int centerX = frame.Width / 2;
        int centerY = frame.Height / 2;
        double background = MeanSquareRingLuminance(frame, centerX, centerY, 8, MarkerSearchRadius);
        (int X, int Y, double Contrast) seed = FindMarkerSeed(frame, centerX, centerY, background);
        if (seed.Contrast < MinimumMarkerPixelContrast)
        {
            return default;
        }

        bool isBright = Luminance(frame.GetPixel(seed.X, seed.Y)) >= background;
        MarkerComponent component = MeasureMarkerComponent(
            frame,
            centerX,
            centerY,
            seed.X,
            seed.Y,
            background,
            isBright);

        int width = component.MaxX - component.MinX + 1;
        int height = component.MaxY - component.MinY + 1;
        double aspectRatio = Math.Max(width, height) / (double)Math.Min(width, height);
        double fill = component.Area / (double)(width * height);
        double componentCenterX = component.SumX / (double)component.Area;
        double componentCenterY = component.SumY / (double)component.Area;
        double centerOffset = Math.Sqrt(
            Math.Pow(componentCenterX - centerX, 2) +
            Math.Pow(componentCenterY - centerY, 2));

        if (component.Area < MinimumMarkerArea ||
            component.Area > MaximumMarkerArea ||
            width < MinimumMarkerSpan ||
            height < MinimumMarkerSpan ||
            width > MaximumMarkerSpan ||
            height > MaximumMarkerSpan ||
            aspectRatio > MaximumMarkerAspectRatio ||
            fill < MinimumMarkerFill ||
            fill > MaximumMarkerFill ||
            centerOffset > MaximumMarkerCenterOffset)
        {
            return default;
        }

        return new FrameStructure(
            true,
            VisualConfidence(seed.Contrast, MinimumMarkerPixelContrast));
    }

    private static (int X, int Y, double Contrast) FindMarkerSeed(
        PixelFrame frame,
        int centerX,
        int centerY,
        double background)
    {
        (int X, int Y, double Contrast) seed = (centerX, centerY, 0);
        for (int y = centerY - 1; y <= centerY + 1; y++)
        {
            for (int x = centerX - 1; x <= centerX + 1; x++)
            {
                double contrast = Math.Abs(Luminance(frame.GetPixel(x, y)) - background);
                if (contrast > seed.Contrast)
                {
                    seed = (x, y, contrast);
                }
            }
        }

        return seed;
    }

    private static MarkerComponent MeasureMarkerComponent(
        PixelFrame frame,
        int centerX,
        int centerY,
        int seedX,
        int seedY,
        double background,
        bool isBright)
    {
        int diameter = (MarkerSearchRadius * 2) + 1;
        var visited = new bool[diameter * diameter];
        var queueX = new int[diameter * diameter];
        var queueY = new int[diameter * diameter];
        int head = 0;
        int tail = 1;
        queueX[0] = seedX;
        queueY[0] = seedY;
        visited[((seedY - centerY + MarkerSearchRadius) * diameter) + seedX - centerX + MarkerSearchRadius] = true;

        var component = new MarkerComponent(0, seedX, seedX, seedY, seedY, 0, 0);
        ReadOnlySpan<int> deltaX = [1, -1, 0, 0];
        ReadOnlySpan<int> deltaY = [0, 0, 1, -1];

        while (head < tail)
        {
            int x = queueX[head];
            int y = queueY[head++];
            component = component.Add(x, y);

            for (int direction = 0; direction < deltaX.Length; direction++)
            {
                int nextX = x + deltaX[direction];
                int nextY = y + deltaY[direction];
                int localX = nextX - centerX + MarkerSearchRadius;
                int localY = nextY - centerY + MarkerSearchRadius;
                if ((uint)localX >= (uint)diameter || (uint)localY >= (uint)diameter)
                {
                    continue;
                }

                int index = (localY * diameter) + localX;
                if (visited[index])
                {
                    continue;
                }

                visited[index] = true;
                double difference = Luminance(frame.GetPixel(nextX, nextY)) - background;
                bool matchesPolarity = isBright
                    ? difference >= MinimumMarkerPixelContrast
                    : difference <= -MinimumMarkerPixelContrast;
                if (matchesPolarity)
                {
                    queueX[tail] = nextX;
                    queueY[tail++] = nextY;
                }
            }
        }

        return component;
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

    private readonly record struct MarkerComponent(
        int Area,
        int MinX,
        int MaxX,
        int MinY,
        int MaxY,
        long SumX,
        long SumY)
    {
        public MarkerComponent Add(int x, int y) =>
            new(
                Area + 1,
                Math.Min(MinX, x),
                Math.Max(MaxX, x),
                Math.Min(MinY, y),
                Math.Max(MaxY, y),
                SumX + x,
                SumY + y);
    }
}
