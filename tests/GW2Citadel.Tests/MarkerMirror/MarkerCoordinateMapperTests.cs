using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;
using Xunit;

namespace GW2Citadel.Tests.MarkerMirror;

public sealed class MarkerCoordinateMapperTests
{
    [Fact]
    public void ToContinentAddsNorthUpScreenOffsetToPlayerPosition()
    {
        var mapper = new MarkerCoordinateMapper();

        MapPoint result = mapper.ToContinent(
            new MapPoint(1000, 1000),
            new ScreenPoint(10, -20),
            0,
            1);

        Assert.Equal(new MapPoint(1010, 980), result);
    }

    [Fact]
    public void ToContinentRotatesScreenOffsetBackToNorthUp()
    {
        var mapper = new MarkerCoordinateMapper();

        MapPoint result = mapper.ToContinent(
            new MapPoint(1000, 1000),
            new ScreenPoint(10, -20),
            MathF.PI / 2,
            1);

        Assert.Equal(new MapPoint(1020, 1010), result);
    }

    [Theory]
    [InlineData(0f, 1005d, 990d)]
    [InlineData(1.5707964f, 1010d, 1005d)]
    [InlineData(3.1415927f, 995d, 1010d)]
    [InlineData(4.712389f, 990d, 995d)]
    public void ToContinentCoversSyntheticQuarterTurnsAndScale(
        float rotation,
        double expectedX,
        double expectedY)
    {
        MapPoint result = new MarkerCoordinateMapper().ToContinent(
            new MapPoint(1000, 1000),
            new ScreenPoint(10, -20),
            rotation,
            2);

        Assert.Equal(expectedX, result.X, 6);
        Assert.Equal(expectedY, result.Y, 6);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ToContinentReturnsInvalidForNonPositiveOrNonFiniteMapScale(float mapScale)
    {
        var mapper = new MarkerCoordinateMapper();
        MapPoint player = new(1000, 1000);
        ScreenPoint offset = new(10, -20);

        MapPoint result = mapper.ToContinent(player, offset, 0, mapScale);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(double.NaN, 0d, 0f)]
    [InlineData(0d, double.PositiveInfinity, 0f)]
    [InlineData(0d, 0d, float.NaN)]
    public void ToContinentReturnsInvalidForNonFiniteCoordinateOrRotation(
        double offsetX,
        double offsetY,
        float rotation)
    {
        var mapper = new MarkerCoordinateMapper();

        MapPoint result = mapper.ToContinent(
            new MapPoint(1000, 1000),
            new ScreenPoint(offsetX, offsetY),
            rotation,
            1);

        Assert.False(result.IsValid);
    }
}
