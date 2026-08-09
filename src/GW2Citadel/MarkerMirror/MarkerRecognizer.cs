using System;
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
        VisibleMarkerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return Array.Empty<RecognizedMarker>();
        }

        int pixelCount = checked(frame.Width * frame.Height);
        var candidates = new bool[pixelCount];
        var colorScores = new double[pixelCount];
        ReadOnlySpan<uint> pixels = frame.Pixels.Span;
        for (int index = 0; index < pixels.Length; index++)
        {
            HsvColor color = ToHsv(pixels[index]);
            if (IsFriendlyMarkerColor(color))
            {
                candidates[index] = true;
                colorScores[index] = ColorScore(color);
            }
        }

        var markers = new List<RecognizedMarker>();
        var visited = new bool[pixelCount];
        var queue = new int[pixelCount];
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
                visited,
                queue);

            RecognizedMarker? marker = Classify(component, frame.Width, frame.Height, settings);
            if (marker is { Confidence: >= MinimumConfidence } recognized)
            {
                markers.Add(recognized);
            }
        }

        return markers;
    }

    private static RecognizedMarker? Classify(
        MarkerComponent component,
        int frameWidth,
        int frameHeight,
        VisibleMarkerSettings settings)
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
            CommanderShapeScore(component, width, height, fill));
        Consider(
            ref best,
            MarkerKind.PartyAndSquad,
            settings.PartyAndSquad,
            ShapeScore(component.Area, width, height, fill, 7, 35, 3, 7, 5, 2, 0.84, 0.28, 0.45, 1));
        Consider(
            ref best,
            MarkerKind.Mentor,
            settings.Mentors,
            ShapeScore(component.Area, width, height, fill, 25, 85, 9, 15, 11, 4, 0.34, 0.16, 0.20, 0.50));
        Consider(
            ref best,
            MarkerKind.SquadMarker,
            settings.SquadMarkers,
            ShapeScore(component.Area, width, height, fill, 20, 121, 5, 11, 7, 3, 1, 0.22, 0.70, 1));

        if (best is null)
        {
            return null;
        }

        double confidence = Math.Clamp(
            (0.30 * (component.ColorScoreTotal / component.Area)) +
            (0.55 * best.Value.ShapeScore) +
            (0.15 * edgeCompleteness),
            0,
            1);
        return new RecognizedMarker(
            best.Value.Kind,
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

    private static double CommanderShapeScore(
        MarkerComponent component,
        int width,
        int height,
        double fill)
    {
        double baseScore = ShapeScore(
            component.Area,
            width,
            height,
            fill,
            25,
            80,
            7,
            13,
            9,
            4,
            0.51,
            0.20,
            0.38,
            0.66);
        if (baseScore < 0)
        {
            return -1;
        }

        double continuity = Math.Clamp(
            component.OrthogonalAdjacencies / (double)component.Area,
            0,
            1);
        return continuity < 0.75
            ? -1
            : (0.6 * baseScore) + (0.4 * continuity);
    }

    private static MarkerComponent MeasureComponent(
        int width,
        int height,
        int seed,
        bool[] candidates,
        double[] colorScores,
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
            0);

        while (head < tail)
        {
            int index = queue[head++];
            int x = index % width;
            int y = index / width;
            int orthogonalAdjacencies = 0;
            if (x > 0 && candidates[index - 1])
            {
                orthogonalAdjacencies++;
            }

            if (y > 0 && candidates[index - width])
            {
                orthogonalAdjacencies++;
            }

            component = component.Add(x, y, colorScores[index], orthogonalAdjacencies);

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

        return component;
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

    private readonly record struct MarkerComponent(
        int Area,
        int MinX,
        int MaxX,
        int MinY,
        int MaxY,
        long SumX,
        long SumY,
        double ColorScoreTotal,
        int OrthogonalAdjacencies)
    {
        public MarkerComponent Add(
            int x,
            int y,
            double colorScore,
            int orthogonalAdjacencies) =>
            new(
                Area + 1,
                Math.Min(MinX, x),
                Math.Max(MaxX, x),
                Math.Min(MinY, y),
                Math.Max(MaxY, y),
                SumX + x,
                SumY + y,
                ColorScoreTotal + colorScore,
                OrthogonalAdjacencies + orthogonalAdjacencies);
    }
}
