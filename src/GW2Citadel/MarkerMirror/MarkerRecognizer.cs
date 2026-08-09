using System;
using System.Buffers;
using System.Collections.Generic;
using GW2Citadel.Map;

namespace GW2Citadel.MarkerMirror;

public readonly record struct RecognizedMarker(
    MarkerKind Kind,
    ScreenPoint Center,
    double Confidence);

public sealed class MarkerRecognizer
{
    private const double MinimumConfidence = 0.86;
    private const double MinimumSaturation = 0.55;
    private const double MinimumValue = 0.70;

    public IReadOnlyList<RecognizedMarker> Recognize(
        PixelFrame frame,
        VisibleMarkerSettings settings) => Recognize(frame, settings, MapMode.Pve);

    public IReadOnlyList<RecognizedMarker> Recognize(
        PixelFrame frame,
        VisibleMarkerSettings settings,
        MapMode mode)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return Array.Empty<RecognizedMarker>();
        }

        int pixelCount = checked(frame.Width * frame.Height);
        bool[] candidates = ArrayPool<bool>.Shared.Rent(pixelCount);
        double[] colorScores = ArrayPool<double>.Shared.Rent(pixelCount);
        byte[] colorFamilies = ArrayPool<byte>.Shared.Rent(pixelCount);
        bool[] visited = ArrayPool<bool>.Shared.Rent(pixelCount);
        int[] queue = ArrayPool<int>.Shared.Rent(pixelCount);
        try
        {
            Array.Clear(candidates, 0, pixelCount);
            Array.Clear(colorScores, 0, pixelCount);
            Array.Clear(colorFamilies, 0, pixelCount);
            Array.Clear(visited, 0, pixelCount);

            ReadOnlySpan<uint> pixels = frame.Pixels.Span;
            for (int index = 0; index < pixels.Length; index++)
            {
                HsvColor color = ToHsv(pixels[index]);
                if (IsFriendlyMarkerColor(color))
                {
                    candidates[index] = true;
                    colorScores[index] = ColorScore(color);
                    colorFamilies[index] = CompetitiveColorFamily(color);
                }
            }

            var markers = new List<RecognizedMarker>();
            for (int index = 0; index < pixelCount; index++)
            {
                if (!candidates[index] || visited[index])
                {
                    continue;
                }

                MarkerComponent component = MeasureComponent(
                    frame.Width,
                    frame.Height,
                    index,
                    candidates,
                    colorScores,
                    colorFamilies,
                    visited,
                    queue);

                RecognizedMarker? marker = Classify(component, frame.Width, frame.Height, settings, mode);
                if (marker is { Confidence: >= MinimumConfidence } recognized)
                {
                    markers.Add(recognized);
                }
            }

            return markers;
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(candidates, clearArray: true);
            ArrayPool<double>.Shared.Return(colorScores, clearArray: true);
            ArrayPool<byte>.Shared.Return(colorFamilies, clearArray: true);
            ArrayPool<bool>.Shared.Return(visited, clearArray: true);
            ArrayPool<int>.Shared.Return(queue, clearArray: true);
        }
    }

    private static RecognizedMarker? Classify(
        MarkerComponent component,
        int frameWidth,
        int frameHeight,
        VisibleMarkerSettings settings,
        MapMode mode)
    {
        int width = component.MaxX - component.MinX + 1;
        int height = component.MaxY - component.MinY + 1;
        double aspect = Math.Max(width, height) / (double)Math.Min(width, height);
        double fill = component.Area / (double)(width * height);
        double edgeCompleteness = component.MinX > 0 &&
            component.MinY > 0 &&
            component.MaxX < frameWidth - 1 &&
            component.MaxY < frameHeight - 1
            ? 1
            : 0;

        if (edgeCompleteness == 0 || aspect > 1.4)
        {
            return null;
        }

        (MarkerKind Kind, double ShapeScore)? best = null;
        Consider(
            ref best,
            MarkerKind.Commander,
            settings.Commanders,
            ShapeScoreWithSilhouette(
                ShapeScore(component.Area, width, height, fill, 25, 80, 7, 13, 9, 4, 0.51, 0.20, 0.38, 0.66),
                component.DiamondSilhouette,
                0.90));
        Consider(
            ref best,
            MarkerKind.PartyAndSquad,
            settings.PartyAndSquad,
            ShapeScoreWithSilhouette(
                ShapeScore(component.Area, width, height, fill, 7, 35, 3, 7, 5, 2, 0.84, 0.28, 0.45, 1),
                component.DotSilhouette,
                0.90));
        Consider(
            ref best,
            MarkerKind.Mentor,
            settings.Mentors,
            ShapeScoreWithSilhouette(
                ShapeScore(component.Area, width, height, fill, 25, 85, 9, 15, 11, 4, 0.34, 0.16, 0.20, 0.50),
                component.StarSilhouette,
                0.90));
        Consider(
            ref best,
            MarkerKind.SquadMarker,
            settings.SquadMarkers,
            ShapeScoreWithSilhouette(
                ShapeScore(component.Area, width, height, fill, 20, 121, 5, 11, 7, 3, 1, 0.22, 0.70, 1),
                component.SquareSilhouette,
                1));

        if (best is null)
        {
            return null;
        }

        MarkerKind resolvedKind = best.Value.Kind;
        if (resolvedKind == MarkerKind.PartyAndSquad && mode is MapMode.Wvw or MapMode.Pvp)
        {
            resolvedKind = CompetitiveDotKind(component, mode);
            if (resolvedKind == MarkerKind.PartyAndSquad)
            {
                return null;
            }
        }

        double confidence = Math.Clamp(
            (0.30 * (component.ColorScoreTotal / component.Area)) +
            (0.55 * best.Value.ShapeScore) +
            (0.15 * edgeCompleteness),
            0,
            1);
        return new RecognizedMarker(
            resolvedKind,
            new ScreenPoint(
                component.SumX / (double)component.Area,
                component.SumY / (double)component.Area),
            confidence);
    }

    private static void Consider(
        ref (MarkerKind Kind, double ShapeScore)? best,
        MarkerKind kind,
        bool enabled,
        double shapeScore)
    {
        if (enabled && shapeScore >= 0 && (best is null || shapeScore > best.Value.ShapeScore))
        {
            best = (kind, shapeScore);
        }
    }

    private static double ShapeScore(
        int area,
        int width,
        int height,
        double fill,
        int minimumArea,
        int maximumArea,
        int minimumSpan,
        int maximumSpan,
        double targetSpan,
        double spanTolerance,
        double targetFill,
        double fillTolerance,
        double minimumFill,
        double maximumFill)
    {
        if (area < minimumArea ||
            area > maximumArea ||
            width < minimumSpan ||
            width > maximumSpan ||
            height < minimumSpan ||
            height > maximumSpan ||
            fill < minimumFill ||
            fill > maximumFill)
        {
            return -1;
        }

        double averageSpan = (width + height) / 2d;
        double spanScore = 1 - Math.Min(1, Math.Abs(averageSpan - targetSpan) / spanTolerance);
        double aspectScore = 1 - Math.Min(1, Math.Abs(width - height) / (double)Math.Max(width, height));
        double fillScore = 1 - Math.Min(1, Math.Abs(fill - targetFill) / fillTolerance);
        return (0.4 * spanScore) + (0.25 * aspectScore) + (0.35 * fillScore);
    }

    private static double ShapeScoreWithSilhouette(
        double baseScore,
        double silhouetteScore,
        double minimumSilhouette)
    {
        if (baseScore < 0 || silhouetteScore < minimumSilhouette)
        {
            return -1;
        }

        return (0.6 * baseScore) + (0.4 * silhouetteScore);
    }

    private static MarkerComponent MeasureComponent(
        int width,
        int height,
        int seed,
        bool[] candidates,
        double[] colorScores,
        byte[] colorFamilies,
        bool[] visited,
        int[] queue)
    {
        int head = 0;
        int tail = 1;
        queue[0] = seed;
        visited[seed] = true;
        var component = new MarkerComponent(
            0,
            seed % width,
            seed % width,
            seed / width,
            seed / width,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0);

        while (head < tail)
        {
            int index = queue[head++];
            int x = index % width;
            int y = index / width;
            component = component.Add(x, y, colorScores[index], colorFamilies[index]);

            for (int deltaY = -1; deltaY <= 1; deltaY++)
            {
                for (int deltaX = -1; deltaX <= 1; deltaX++)
                {
                    if (deltaX == 0 && deltaY == 0)
                    {
                        continue;
                    }

                    int nextX = x + deltaX;
                    int nextY = y + deltaY;
                    if ((uint)nextX >= (uint)width || (uint)nextY >= (uint)height)
                    {
                        continue;
                    }

                    int nextIndex = (nextY * width) + nextX;
                    if (!visited[nextIndex] && candidates[nextIndex])
                    {
                        visited[nextIndex] = true;
                        queue[tail++] = nextIndex;
                    }
                }
            }
        }

        return component.WithSilhouettes(
            ScoreSilhouette(queue, tail, width, component, MarkerSilhouette.Diamond),
            ScoreSilhouette(queue, tail, width, component, MarkerSilhouette.Dot),
            ScoreSilhouette(queue, tail, width, component, MarkerSilhouette.Star),
            ScoreSilhouette(queue, tail, width, component, MarkerSilhouette.Square));
    }

    private static double ScoreSilhouette(
        int[] componentPixels,
        int componentPixelCount,
        int frameWidth,
        MarkerComponent component,
        MarkerSilhouette silhouette)
    {
        int componentWidth = component.MaxX - component.MinX + 1;
        int componentHeight = component.MaxY - component.MinY + 1;
        int expectedPixels = 0;
        for (int y = 0; y < componentHeight; y++)
        {
            for (int x = 0; x < componentWidth; x++)
            {
                if (MatchesSilhouette(x, y, componentWidth, componentHeight, silhouette))
                {
                    expectedPixels++;
                }
            }
        }

        int intersection = 0;
        for (int index = 0; index < componentPixelCount; index++)
        {
            int pixelIndex = componentPixels[index];
            int localX = (pixelIndex % frameWidth) - component.MinX;
            int localY = (pixelIndex / frameWidth) - component.MinY;
            if (MatchesSilhouette(localX, localY, componentWidth, componentHeight, silhouette))
            {
                intersection++;
            }
        }

        return (2d * intersection) / (component.Area + expectedPixels);
    }

    private static bool MatchesSilhouette(
        int x,
        int y,
        int width,
        int height,
        MarkerSilhouette silhouette)
    {
        if (silhouette == MarkerSilhouette.Square)
        {
            return true;
        }

        const double alignmentTolerance = 1e-9;
        double normalizedX = width == 1 ? 0 : ((2d * x) / (width - 1)) - 1;
        double normalizedY = height == 1 ? 0 : ((2d * y) / (height - 1)) - 1;
        return silhouette switch
        {
            MarkerSilhouette.Diamond =>
                Math.Abs(normalizedX) + Math.Abs(normalizedY) <= 1 + alignmentTolerance,
            MarkerSilhouette.Dot =>
                (normalizedX * normalizedX) + (normalizedY * normalizedY) <= 1.25 + alignmentTolerance,
            MarkerSilhouette.Star =>
                Math.Abs(normalizedX) <= alignmentTolerance ||
                Math.Abs(normalizedY) <= alignmentTolerance ||
                Math.Abs(Math.Abs(normalizedX) - Math.Abs(normalizedY)) <= alignmentTolerance,
            _ => false
        };
    }

    private static bool IsFriendlyMarkerColor(HsvColor color)
    {
        bool hueInMarkerBand = color.Hue <= 70 ||
            (color.Hue >= 100 && color.Hue <= 245) ||
            color.Hue >= 270;
        return hueInMarkerBand &&
            color.Saturation >= MinimumSaturation &&
            color.Value >= MinimumValue;
    }

    private static double ColorScore(HsvColor color)
    {
        double saturationScore = Math.Clamp(
            (color.Saturation - MinimumSaturation) / (0.75 - MinimumSaturation),
            0,
            1);
        double valueScore = Math.Clamp(
            (color.Value - MinimumValue) / (0.85 - MinimumValue),
            0,
            1);
        return Math.Min(saturationScore, valueScore);
    }

    private static byte CompetitiveColorFamily(HsvColor color)
    {
        if (color.Hue <= 28 || color.Hue >= 342) return 1;
        if (color.Hue is >= 90 and <= 170) return 2;
        if (color.Hue is >= 185 and <= 255) return 3;
        return 0;
    }

    private static MarkerKind CompetitiveDotKind(MarkerComponent component, MapMode mode)
    {
        int threshold = Math.Max(1, (int)Math.Ceiling(component.Area * 0.70));
        if (component.RedPixels >= threshold) return MarkerKind.TeamRed;
        if (component.BluePixels >= threshold) return MarkerKind.TeamBlue;
        if (mode == MapMode.Wvw && component.GreenPixels >= threshold) return MarkerKind.TeamGreen;
        return MarkerKind.PartyAndSquad;
    }

    private static HsvColor ToHsv(uint color)
    {
        double red = ((color >> 16) & 0xff) / 255d;
        double green = ((color >> 8) & 0xff) / 255d;
        double blue = (color & 0xff) / 255d;
        double maximum = Math.Max(red, Math.Max(green, blue));
        double minimum = Math.Min(red, Math.Min(green, blue));
        double delta = maximum - minimum;

        double hue = delta == 0
            ? 0
            : maximum == red
                ? 60 * (((green - blue) / delta) % 6)
                : maximum == green
                    ? 60 * (((blue - red) / delta) + 2)
                    : 60 * (((red - green) / delta) + 4);
        if (hue < 0)
        {
            hue += 360;
        }

        return new HsvColor(
            hue,
            maximum == 0 ? 0 : delta / maximum,
            maximum);
    }

    private readonly record struct HsvColor(double Hue, double Saturation, double Value);

    private enum MarkerSilhouette
    {
        Diamond,
        Dot,
        Star,
        Square
    }

    private readonly record struct MarkerComponent(
        int Area,
        int MinX,
        int MaxX,
        int MinY,
        int MaxY,
        long SumX,
        long SumY,
        double ColorScoreTotal,
        int RedPixels,
        int GreenPixels,
        int BluePixels,
        double DiamondSilhouette,
        double DotSilhouette,
        double StarSilhouette,
        double SquareSilhouette)
    {
        public MarkerComponent Add(
            int x,
            int y,
            double colorScore,
            byte colorFamily) =>
            new(
                Area + 1,
                Math.Min(MinX, x),
                Math.Max(MaxX, x),
                Math.Min(MinY, y),
                Math.Max(MaxY, y),
                SumX + x,
                SumY + y,
                ColorScoreTotal + colorScore,
                RedPixels + (colorFamily == 1 ? 1 : 0),
                GreenPixels + (colorFamily == 2 ? 1 : 0),
                BluePixels + (colorFamily == 3 ? 1 : 0),
                DiamondSilhouette,
                DotSilhouette,
                StarSilhouette,
                SquareSilhouette);

        public MarkerComponent WithSilhouettes(
            double diamondSilhouette,
            double dotSilhouette,
            double starSilhouette,
            double squareSilhouette) =>
            this with
            {
                DiamondSilhouette = diamondSilhouette,
                DotSilhouette = dotSilhouette,
                StarSilhouette = starSilhouette,
                SquareSilhouette = squareSilhouette
            };
    }
}
