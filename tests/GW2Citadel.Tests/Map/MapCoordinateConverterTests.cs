using System;
using System.Numerics;
using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MapCoordinateConverterTests
{
    private static readonly MapMetadata Map = new(
        38,
        "Test Map",
        "Public",
        1,
        1,
        new MapRectangle(new MapPoint(-1000, -1000), new MapPoint(1000, 1000)),
        new MapRectangle(new MapPoint(10000, 20000), new MapPoint(12000, 22000)));

    [Fact]
    public void MapCenterConvertsToContinentCenter()
    {
        var point = MapCoordinateConverter.ToContinent(Vector3.Zero, Map);

        Assert.Equal(11000, point.X, 3);
        Assert.Equal(21000, point.Y, 3);
        Assert.True(point.IsValid);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 90)]
    [InlineData(0, -1, 180)]
    [InlineData(-1, 0, 270)]
    public void FacingUsesAvatarXAndZ(float x, float z, double expected)
    {
        Assert.Equal(expected, MapCoordinateConverter.FacingDegrees(new Vector3(x, 0, z)), 3);
    }

    [Fact]
    public void ZeroSizedMapRectangleReturnsInvalidPoint()
    {
        var invalid = Map with
        {
            MapRect = new MapRectangle(new MapPoint(1, 1), new MapPoint(1, 1))
        };

        Assert.False(MapCoordinateConverter.ToContinent(Vector3.Zero, invalid).IsValid);
    }
}
