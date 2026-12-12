using System.Numerics;
using GW2Citadel.Core;
using GW2Citadel.MarkerMirror;
using Xunit;

namespace GW2Citadel.Tests.MarkerMirror;

public sealed class MinimapGeometryTests
{
    [Fact]
    public void LocatePlacesBottomRightCompassAtTenPixelInset()
    {
        var client = new PixelRect(0, 0, 1920, 1080);

        PixelRect result = MinimapGeometry.Locate(client, State(compassWidth: 320, compassHeight: 240));

        Assert.Equal(new PixelRect(1590, 830, 320, 240), result);
    }

    [Fact]
    public void LocatePlacesTopRightCompassAtTenPixelInset()
    {
        var client = new PixelRect(0, 0, 1920, 1080);

        PixelRect result = MinimapGeometry.Locate(client, State(compassWidth: 320, compassHeight: 240, topRight: true));

        Assert.Equal(new PixelRect(1590, 10, 320, 240), result);
    }

    [Fact]
    public void LocateUsesScreenSpaceClientOrigin()
    {
        var client = new PixelRect(100, 50, 1280, 720);

        PixelRect result = MinimapGeometry.Locate(client, State(compassWidth: 300, compassHeight: 200));

        Assert.Equal(new PixelRect(1070, 560, 300, 200), result);
    }

    [Theory]
    [InlineData(0, 240)]
    [InlineData(320, 0)]
    [InlineData(99, 240)]
    [InlineData(320, 99)]
    [InlineData(1921, 240)]
    [InlineData(320, 1081)]
    public void LocateRejectsUnsafeCompassDimensions(int compassWidth, int compassHeight)
    {
        var client = new PixelRect(0, 0, 1920, 1080);

        PixelRect result = MinimapGeometry.Locate(
            client,
            State(compassWidth: (ushort)compassWidth, compassHeight: (ushort)compassHeight));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void CalibrationBecomesReadyOnlyAfterThreeStableStructuredFrames()
    {
        var calibration = new MinimapCalibration();
        PixelRect client = new(0, 0, 1920, 1080);
        MumbleState state = State(compassWidth: 320, compassHeight: 240);
        PixelRect candidate = MinimapGeometry.Locate(client, state);

        CalibrationResult first = calibration.Validate(Frame(client, state), candidate);
        CalibrationResult second = calibration.Validate(Frame(client, state), candidate);
        CalibrationResult third = calibration.Validate(Frame(client, state), candidate);

        Assert.Equal(CalibrationStatus.Calibrating, first.Status);
        Assert.False(first.Rectangle.IsValid);
        Assert.False(first.IsValid);
        Assert.Equal(CalibrationStatus.Calibrating, second.Status);
        Assert.False(second.Rectangle.IsValid);
        Assert.Equal(CalibrationStatus.Ready, third.Status);
        Assert.Equal(candidate, third.Rectangle);
        Assert.True(third.IsValid);
        Assert.InRange(third.Confidence, 0.8, 1.0);
    }

    [Theory]
    [InlineData(SignatureChange.ClientSize)]
    [InlineData(SignatureChange.CompassSize)]
    [InlineData(SignatureChange.CompassPlacement)]
    [InlineData(SignatureChange.MapId)]
    public void CalibrationClearsUsableRectangleWhenSignatureChanges(SignatureChange change)
    {
        var calibration = new MinimapCalibration();
        PixelRect client = change == SignatureChange.CompassPlacement
            ? new PixelRect(0, 0, 1920, 240)
            : new PixelRect(0, 0, 1920, 1080);
        MumbleState state = State(
            compassWidth: 320,
            compassHeight: 240,
            topRight: change == SignatureChange.ClientSize);
        PixelRect candidate = MinimapGeometry.Locate(client, state);
        CalibrateReady(calibration, client, state, candidate);

        (PixelRect changedClient, MumbleState changedState) = change switch
        {
            SignatureChange.ClientSize => (client with { Height = 1200 }, state),
            SignatureChange.CompassSize => (client, state with { CompassWidth = 340 }),
            SignatureChange.CompassPlacement => (client, state with { UiState = 4 }),
            SignatureChange.MapId => (client, state with { MapId = state.MapId + 1 }),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
        PixelRect changedCandidate = MinimapGeometry.Locate(changedClient, changedState);
        if (change is SignatureChange.ClientSize or SignatureChange.CompassPlacement)
        {
            Assert.Equal(candidate, changedCandidate);
        }

        CalibrationResult result = calibration.Validate(
            Frame(changedClient, changedState),
            changedCandidate);

        Assert.Equal(CalibrationStatus.Calibrating, result.Status);
        Assert.False(result.Rectangle.IsValid);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CalibrationRejectsFramesWithoutRequiredMinimapStructure(bool hasBoundary, bool hasCenterMarker)
    {
        var calibration = new MinimapCalibration();
        PixelRect client = new(0, 0, 1920, 1080);
        MumbleState state = State(compassWidth: 320, compassHeight: 240);
        PixelRect candidate = MinimapGeometry.Locate(client, state);

        CalibrationResult result = calibration.Validate(
            Frame(client, state, hasBoundary: hasBoundary, hasCenterMarker: hasCenterMarker),
            candidate);

        Assert.Equal(CalibrationStatus.Calibrating, result.Status);
        Assert.False(result.IsValid);
        Assert.Equal(0, result.Confidence);
    }

    [Theory]
    [InlineData(CenterPattern.SolidBlock)]
    [InlineData(CenterPattern.HorizontalLabel)]
    [InlineData(CenterPattern.CheckeredTerrain)]
    public void CalibrationRejectsCenteredContrastWithoutMarkerLikeShape(CenterPattern centerPattern)
    {
        var calibration = new MinimapCalibration();
        PixelRect client = new(0, 0, 1920, 1080);
        MumbleState state = State(compassWidth: 320, compassHeight: 240);
        PixelRect candidate = MinimapGeometry.Locate(client, state);

        CalibrationResult result = calibration.Validate(
            Frame(client, state, centerPattern: centerPattern),
            candidate);

        Assert.Equal(CalibrationStatus.Calibrating, result.Status);
        Assert.False(result.IsValid);
        Assert.Equal(0, result.Confidence);
    }

    [Fact]
    public void CalibrationRequiresThreeFramesAgainAfterBoundaryChanges()
    {
        var calibration = new MinimapCalibration();
        PixelRect client = new(0, 0, 1920, 1080);
        MumbleState state = State(compassWidth: 320, compassHeight: 240);
        PixelRect candidate = MinimapGeometry.Locate(client, state);
        Assert.Equal(CalibrationStatus.Calibrating, calibration.Validate(Frame(client, state), candidate).Status);
        Assert.Equal(CalibrationStatus.Calibrating, calibration.Validate(Frame(client, state), candidate).Status);

        CalibrationResult changed = calibration.Validate(Frame(client, state, boundaryColor: 0xff303030), candidate);
        CalibrationResult secondChanged = calibration.Validate(Frame(client, state, boundaryColor: 0xff303030), candidate);
        CalibrationResult thirdChanged = calibration.Validate(Frame(client, state, boundaryColor: 0xff303030), candidate);

        Assert.Equal(CalibrationStatus.Calibrating, changed.Status);
        Assert.Equal(CalibrationStatus.Calibrating, secondChanged.Status);
        Assert.Equal(CalibrationStatus.Ready, thirdChanged.Status);
    }

    private static void CalibrateReady(
        MinimapCalibration calibration,
        PixelRect client,
        MumbleState state,
        PixelRect candidate)
    {
        calibration.Validate(Frame(client, state), candidate);
        calibration.Validate(Frame(client, state), candidate);
        Assert.True(calibration.Validate(Frame(client, state), candidate).IsValid);
    }

    private static PixelFrame Frame(
        PixelRect client,
        MumbleState state,
        bool hasBoundary = true,
        bool hasCenterMarker = true,
        uint boundaryColor = 0xff101010,
        CenterPattern centerPattern = CenterPattern.MarkerCross)
    {
        PixelRect candidate = MinimapGeometry.Locate(client, state);
        var pixels = new uint[candidate.Width * candidate.Height];
        Array.Fill(pixels, 0xff506450);

        if (hasBoundary)
        {
            for (int y = 0; y < candidate.Height; y++)
            {
                for (int x = 0; x < candidate.Width; x++)
                {
                    if (x < 2 || y < 2 || x >= candidate.Width - 2 || y >= candidate.Height - 2)
                    {
                        pixels[(y * candidate.Width) + x] = boundaryColor;
                    }
                }
            }
        }

        if (hasCenterMarker)
        {
            int centerX = candidate.Width / 2;
            int centerY = candidate.Height / 2;
            switch (centerPattern)
            {
                case CenterPattern.MarkerCross:
                    for (int offset = -4; offset <= 4; offset++)
                    {
                        pixels[(centerY * candidate.Width) + centerX + offset] = 0xfff0f0f0;
                        pixels[((centerY + offset) * candidate.Width) + centerX] = 0xfff0f0f0;
                    }
                    break;
                case CenterPattern.SolidBlock:
                    FillRectangle(pixels, candidate.Width, centerX - 4, centerY - 4, 9, 9);
                    break;
                case CenterPattern.HorizontalLabel:
                    FillRectangle(pixels, candidate.Width, centerX - 12, centerY - 1, 25, 3);
                    break;
                case CenterPattern.CheckeredTerrain:
                    for (int y = -4; y <= 4; y++)
                    {
                        for (int x = -4; x <= 4; x++)
                        {
                            if (((x + y) & 1) == 0)
                            {
                                pixels[((centerY + y) * candidate.Width) + centerX + x] = 0xfff0f0f0;
                            }
                        }
                    }
                    break;
            }
        }

        return new PixelFrame(candidate.Width, candidate.Height, pixels, client, state);
    }

    private static void FillRectangle(uint[] pixels, int stride, int x, int y, int width, int height)
    {
        for (int row = y; row < y + height; row++)
        {
            for (int column = x; column < x + width; column++)
            {
                pixels[(row * stride) + column] = 0xfff0f0f0;
            }
        }
    }

    private static MumbleState State(ushort compassWidth, ushort compassHeight, bool topRight = false) =>
        new(
            IsConnected: true,
            UiTick: 1,
            MapId: 15,
            AvatarPosition: Vector3.Zero,
            AvatarFront: Vector3.UnitZ,
            UiState: topRight ? 4u : 0u,
            CompassWidth: compassWidth,
            CompassHeight: compassHeight);

    public enum SignatureChange
    {
        ClientSize,
        CompassSize,
        CompassPlacement,
        MapId
    }

    public enum CenterPattern
    {
        MarkerCross,
        SolidBlock,
        HorizontalLabel,
        CheckeredTerrain
    }
}
