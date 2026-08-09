using System.Numerics;
using GW2Citadel.Core;
using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;
using Xunit;

namespace GW2Citadel.Tests.MarkerMirror;

public sealed class MarkerRecognizerTests
{
    private const uint Terrain = 0xff506450;
    private const uint CommanderPink = 0xffff36c9;
    private const uint PartyGreen = 0xff28e8a2;
    private const uint MentorGold = 0xffffc12b;
    private const uint SquadBlue = 0xff3f78ff;

    [Fact]
    public void RecognizeReturnsEnabledFriendlyMarkerShapesWithBoundedConfidence()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 8, centerY: 8, radius: 4, CommanderPink);
                DrawDot(pixels, centerX: 22, centerY: 8, radius: 2, PartyGreen);
                DrawStar(pixels, centerX: 36, centerY: 9, radius: 5, MentorGold);
                DrawSquare(pixels, centerX: 10, centerY: 28, radius: 3, SquadBlue);
            });

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Collection(
            markers.OrderBy(marker => marker.Center.Y).ThenBy(marker => marker.Center.X),
            marker => AssertMarker(marker, MarkerKind.Commander, new ScreenPoint(8, 8)),
            marker => AssertMarker(marker, MarkerKind.PartyAndSquad, new ScreenPoint(22, 8)),
            marker => AssertMarker(marker, MarkerKind.Mentor, new ScreenPoint(36, 9)),
            marker => AssertMarker(marker, MarkerKind.SquadMarker, new ScreenPoint(10, 28)));
        Assert.All(markers, marker => Assert.InRange(marker.Confidence, 0.86, 1));
    }

    [Fact]
    public void RecognizeOmitsKindsDisabledInSettings()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 8, centerY: 8, radius: 4, CommanderPink);
                DrawDot(pixels, centerX: 22, centerY: 8, radius: 2, PartyGreen);
                DrawStar(pixels, centerX: 36, centerY: 9, radius: 5, MentorGold);
                DrawSquare(pixels, centerX: 10, centerY: 28, radius: 3, SquadBlue);
            });

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(
                Enabled: true,
                Commanders: false,
                PartyAndSquad: true,
                Mentors: false,
                SquadMarkers: true));

        Assert.DoesNotContain(markers, marker => marker.Kind == MarkerKind.Commander);
        Assert.DoesNotContain(markers, marker => marker.Kind == MarkerKind.Mentor);
        Assert.Contains(markers, marker => marker.Kind == MarkerKind.PartyAndSquad);
        Assert.Contains(markers, marker => marker.Kind == MarkerKind.SquadMarker);
    }

    [Fact]
    public void RecognizeReturnsNothingWhenFeatureIsDisabled()
    {
        PixelFrame frame = Frame(
            pixels => DrawDiamond(pixels, centerX: 8, centerY: 8, radius: 4, CommanderPink));

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings());

        Assert.Empty(markers);
    }

    [Fact]
    public void RecognizeRejectsNeutralTerrainColors()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 8, centerY: 8, radius: 4, 0xff70866c);
                DrawDot(pixels, centerX: 22, centerY: 8, radius: 2, 0xff9b9279);
                DrawStar(pixels, centerX: 36, centerY: 9, radius: 5, 0xff6f7b83);
            });

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Empty(markers);
    }

    [Fact]
    public void RecognizeRejectsShapesClippedByFrameEdges()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 0, centerY: 10, radius: 4, CommanderPink);
                DrawStar(pixels, centerX: 47, centerY: 28, radius: 5, MentorGold);
            });

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Empty(markers);
    }

    private static void AssertMarker(RecognizedMarker marker, MarkerKind kind, ScreenPoint center)
    {
        Assert.Equal(kind, marker.Kind);
        Assert.Equal(center, marker.Center);
        Assert.InRange(marker.Confidence, 0, 1);
    }

    private static PixelFrame Frame(Action<uint[]> draw)
    {
        const int width = 48;
        const int height = 40;
        var pixels = new uint[width * height];
        Array.Fill(pixels, Terrain);
        draw(pixels);

        return new PixelFrame(
            width,
            height,
            pixels,
            new PixelRect(100, 200, 1280, 720),
            new MumbleState(
                IsConnected: true,
                UiTick: 1,
                MapId: 15,
                AvatarPosition: Vector3.Zero,
                AvatarFront: Vector3.UnitZ));
    }

    private static void DrawDiamond(uint[] pixels, int centerX, int centerY, int radius, uint color)
    {
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if (Math.Abs(x) + Math.Abs(y) <= radius)
                {
                    SetPixel(pixels, centerX + x, centerY + y, color);
                }
            }
        }
    }

    private static void DrawDot(uint[] pixels, int centerX, int centerY, int radius, uint color)
    {
        int squaredLimit = (radius * radius) + 1;
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if ((x * x) + (y * y) <= squaredLimit)
                {
                    SetPixel(pixels, centerX + x, centerY + y, color);
                }
            }
        }
    }

    private static void DrawStar(uint[] pixels, int centerX, int centerY, int radius, uint color)
    {
        for (int offset = -radius; offset <= radius; offset++)
        {
            SetPixel(pixels, centerX + offset, centerY, color);
            SetPixel(pixels, centerX, centerY + offset, color);
            SetPixel(pixels, centerX + offset, centerY + offset, color);
            SetPixel(pixels, centerX + offset, centerY - offset, color);
        }
    }

    private static void DrawSquare(uint[] pixels, int centerX, int centerY, int radius, uint color)
    {
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                SetPixel(pixels, centerX + x, centerY + y, color);
            }
        }
    }

    private static void SetPixel(uint[] pixels, int x, int y, uint color)
    {
        const int width = 48;
        const int height = 40;
        if ((uint)x < width && (uint)y < height)
        {
            pixels[(y * width) + x] = color;
        }
    }
}
