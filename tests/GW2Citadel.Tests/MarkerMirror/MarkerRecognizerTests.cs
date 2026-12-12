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
    private const uint TeamRed = 0xffef493d;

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

    [Theory]
    [InlineData(MarkerKind.Commander)]
    [InlineData(MarkerKind.PartyAndSquad)]
    [InlineData(MarkerKind.Mentor)]
    [InlineData(MarkerKind.SquadMarker)]
    public void RecognizeOmitsEachKindDisabledInSettings(MarkerKind disabledKind)
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 8, centerY: 8, radius: 4, CommanderPink);
                DrawDot(pixels, centerX: 22, centerY: 8, radius: 2, PartyGreen);
                DrawStar(pixels, centerX: 36, centerY: 9, radius: 5, MentorGold);
                DrawSquare(pixels, centerX: 10, centerY: 28, radius: 3, SquadBlue);
            });

        var settings = new VisibleMarkerSettings(
            Enabled: true,
            Commanders: disabledKind != MarkerKind.Commander,
            PartyAndSquad: disabledKind != MarkerKind.PartyAndSquad,
            Mentors: disabledKind != MarkerKind.Mentor,
            SquadMarkers: disabledKind != MarkerKind.SquadMarker);
        MarkerKind[] expectedKinds = disabledKind switch
        {
            MarkerKind.Commander =>
                [MarkerKind.PartyAndSquad, MarkerKind.Mentor, MarkerKind.SquadMarker],
            MarkerKind.PartyAndSquad =>
                [MarkerKind.Commander, MarkerKind.Mentor, MarkerKind.SquadMarker],
            MarkerKind.Mentor =>
                [MarkerKind.Commander, MarkerKind.PartyAndSquad, MarkerKind.SquadMarker],
            MarkerKind.SquadMarker =>
                [MarkerKind.Commander, MarkerKind.PartyAndSquad, MarkerKind.Mentor],
            _ => throw new ArgumentOutOfRangeException(nameof(disabledKind))
        };

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(frame, settings);

        Assert.Equal(
            expectedKinds.OrderBy(kind => kind),
            markers.Select(marker => marker.Kind).OrderBy(kind => kind));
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

    [Theory]
    [InlineData(MapMode.Wvw, TeamRed, MarkerKind.TeamRed)]
    [InlineData(MapMode.Wvw, PartyGreen, MarkerKind.TeamGreen)]
    [InlineData(MapMode.Wvw, SquadBlue, MarkerKind.TeamBlue)]
    [InlineData(MapMode.Pvp, TeamRed, MarkerKind.TeamRed)]
    [InlineData(MapMode.Pvp, SquadBlue, MarkerKind.TeamBlue)]
    public void RecognizeClassifiesCompetitiveTeamDots(MapMode mode, uint color, MarkerKind expected)
    {
        PixelFrame frame = Frame(pixels => DrawDot(pixels, 22, 8, 2, color));

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true),
            mode);

        Assert.Equal(expected, Assert.Single(markers).Kind);
    }

    [Fact]
    public void RecognizeDoesNotTreatGreenDotAsPvpTeam()
    {
        PixelFrame frame = Frame(pixels => DrawDot(pixels, 22, 8, 2, PartyGreen));

        Assert.Empty(new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true),
            MapMode.Pvp));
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
    public void RecognizeRejectsCommanderColorWithCheckerboardSilhouette()
    {
        PixelFrame frame = Frame(
            pixels => DrawCheckerboard(pixels, centerX: 8, centerY: 8, radius: 4, CommanderPink));

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Empty(markers);
    }

    [Theory]
    [InlineData(WrongSilhouette.HollowCommanderSquare)]
    [InlineData(WrongSilhouette.PerforatedPartyDot)]
    [InlineData(WrongSilhouette.HollowMentorSquare)]
    [InlineData(WrongSilhouette.PuncturedSquadSquare)]
    [InlineData(WrongSilhouette.PuncturedLargeSquadSquare)]
    public void RecognizeRejectsSameColorWrongSilhouettes(WrongSilhouette silhouette)
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                switch (silhouette)
                {
                    case WrongSilhouette.HollowCommanderSquare:
                        DrawHollowSquare(pixels, centerX: 12, centerY: 12, radius: 4, CommanderPink);
                        break;
                    case WrongSilhouette.PerforatedPartyDot:
                        DrawPerforatedSquare(pixels, centerX: 12, centerY: 12, radius: 2, PartyGreen);
                        break;
                    case WrongSilhouette.HollowMentorSquare:
                        DrawHollowSquare(pixels, centerX: 20, centerY: 14, radius: 5, MentorGold);
                        break;
                    case WrongSilhouette.PuncturedSquadSquare:
                        DrawSquare(pixels, centerX: 32, centerY: 24, radius: 3, SquadBlue);
                        SetPixel(pixels, 32, 24, Terrain);
                        break;
                    case WrongSilhouette.PuncturedLargeSquadSquare:
                        DrawSquare(pixels, centerX: 32, centerY: 24, radius: 5, SquadBlue);
                        SetPixel(pixels, 32, 24, Terrain);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(silhouette));
                }
            });

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Empty(markers);
    }

    [Fact]
    public void RecognizeRejectsBrightNeutralTerrainPatterns()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 10, centerY: 10, radius: 4, 0xfff4f4f4);
                DrawSquare(pixels, centerX: 30, centerY: 26, radius: 3, 0xffffffff);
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

    [Theory]
    [InlineData("north-up-synthetic.ppm", MarkerKind.Commander)]
    [InlineData("rotating-synthetic.ppm", MarkerKind.Mentor)]
    public void RecognizeLoadsPrivacySafeFixtureFiles(string fixtureName, MarkerKind expected)
    {
        PixelFrame frame = LoadPpmFixture(fixtureName);

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Equal(expected, Assert.Single(markers).Kind);
    }

    [Theory]
    [InlineData(128, 96, 3)]
    [InlineData(256, 144, 4)]
    [InlineData(384, 216, 5)]
    public void RecognizeSyntheticCommanderAcrossResolutionAndUiScale(
        int width,
        int height,
        int radius)
    {
        var pixels = new uint[checked(width * height)];
        Array.Fill(pixels, Terrain);
        DrawDiamond(pixels, width, height, width / 2, height / 2, radius, CommanderPink);
        var frame = new PixelFrame(
            width,
            height,
            pixels,
            new PixelRect(0, 0, width, height),
            new MumbleState(true, 1, 15, Vector3.Zero, Vector3.UnitZ));

        IReadOnlyList<RecognizedMarker> markers = new MarkerRecognizer().Recognize(
            frame,
            new VisibleMarkerSettings(Enabled: true));

        Assert.Equal(MarkerKind.Commander, Assert.Single(markers).Kind);
    }

    [Fact]
    public void RecognizeFailsClosedForOverlappingDifferentMarkerShapes()
    {
        PixelFrame frame = Frame(
            pixels =>
            {
                DrawDiamond(pixels, centerX: 20, centerY: 20, radius: 4, CommanderPink);
                DrawSquare(pixels, centerX: 20, centerY: 20, radius: 3, SquadBlue);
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

    private static PixelFrame LoadPpmFixture(string fixtureName)
    {
        string path = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "MarkerMirror",
            fixtureName);
        var tokens = new List<string>();
        foreach (string line in File.ReadLines(path))
        {
            string content = line.Split('#', 2)[0];
            tokens.AddRange(content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }

        using IEnumerator<string> values = tokens.GetEnumerator();
        string Next() => values.MoveNext()
            ? values.Current
            : throw new InvalidDataException($"Fixture {fixtureName} ended early.");
        Assert.Equal("P3", Next());
        int width = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture);
        int height = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("255", Next());
        var pixels = new uint[checked(width * height)];
        for (int index = 0; index < pixels.Length; index++)
        {
            uint red = uint.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture);
            uint green = uint.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture);
            uint blue = uint.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture);
            pixels[index] = 0xff000000u | (red << 16) | (green << 8) | blue;
        }

        Assert.False(values.MoveNext());
        return new PixelFrame(
            width,
            height,
            pixels,
            new PixelRect(0, 0, width, height),
            new MumbleState(true, 1, 15, Vector3.Zero, Vector3.UnitZ));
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
                    int pixelX = centerX + x;
                    int pixelY = centerY + y;
                    if ((uint)pixelX < width && (uint)pixelY < height)
                    {
                        pixels[(pixelY * width) + pixelX] = color;
                    }
                }
            }
        }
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

    private static void DrawCheckerboard(uint[] pixels, int centerX, int centerY, int radius, uint color)
    {
        for (int y = -radius; y <= radius; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                if (((x + y) & 1) == 0)
                {
                    SetPixel(pixels, centerX + x, centerY + y, color);
                }
            }
        }
    }

    private static void DrawPerforatedSquare(
        uint[] pixels,
        int centerX,
        int centerY,
        int radius,
        uint color)
    {
        DrawSquare(pixels, centerX, centerY, radius, color);
        SetPixel(pixels, centerX - 1, centerY - 1, Terrain);
        SetPixel(pixels, centerX + 1, centerY - 1, Terrain);
        SetPixel(pixels, centerX - 1, centerY + 1, Terrain);
        SetPixel(pixels, centerX + 1, centerY + 1, Terrain);
    }

    private static void DrawHollowSquare(
        uint[] pixels,
        int centerX,
        int centerY,
        int radius,
        uint color)
    {
        for (int offset = -radius; offset <= radius; offset++)
        {
            SetPixel(pixels, centerX + offset, centerY - radius, color);
            SetPixel(pixels, centerX + offset, centerY + radius, color);
            SetPixel(pixels, centerX - radius, centerY + offset, color);
            SetPixel(pixels, centerX + radius, centerY + offset, color);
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

    public enum WrongSilhouette
    {
        HollowCommanderSquare,
        PerforatedPartyDot,
        HollowMentorSquare,
        PuncturedSquadSquare,
        PuncturedLargeSquadSquare
    }
}
