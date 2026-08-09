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

        Assert.Equal(new PixelRect(1580, 830, 320, 240), result);
    }

    [Fact]
    public void LocatePlacesTopRightCompassAtTenPixelInset()
    {
        var client = new PixelRect(0, 0, 1920, 1080);

        PixelRect result = MinimapGeometry.Locate(client, State(compassWidth: 320, compassHeight: 240, topRight: true));

        Assert.Equal(new PixelRect(1580, 10, 320, 240), result);
    }

    [Fact]
    public void LocateUsesScreenSpaceClientOrigin()
    {
        var client = new PixelRect(100, 50, 1280, 720);

        PixelRect result = MinimapGeometry.Locate(client, State(compassWidth: 300, compassHeight: 200));

        Assert.Equal(new PixelRect(1060, 560, 300, 200), result);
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
        MumbleState state = State(compassWidth: 320, compassHeight: 240);
        PixelRect candidate = MinimapGeometry.Locate(client, state);
        CalibrateReady(calibration, client, state, candidate);

        (PixelRect changedClient, MumbleState changedState) = change switch
        {
            SignatureChange.ClientSize => (new PixelRect(-80, 0, 2000, 1080), state),
            SignatureChange.CompassSize => (client, state with { CompassWidth = 340 }),
            SignatureChange.CompassPlacement => (client, state with { UiState = 4 }),
            SignatureChange.MapId => (client, state with { MapId = state.MapId + 1 }),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
        PixelRect changedCandidate = MinimapGeometry.Locate(changedClient, changedState);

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
        uint boundaryColor = 0xff101010)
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
            for (int offset = -4; offset <= 4; offset++)
            {
                pixels[(centerY * candidate.Width) + centerX + offset] = 0xfff0f0f0;
                pixels[((centerY + offset) * candidate.Width) + centerX] = 0xfff0f0f0;
            }
        }

        return new PixelFrame(candidate.Width, candidate.Height, pixels, client, state);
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
}
