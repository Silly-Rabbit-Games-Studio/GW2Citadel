using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MinimapProjectionTests
{
    [Theory]
    [InlineData(1, 81920, 114688, 8)]
    [InlineData(2, 16384, 16384, 6)]
    public void WorldViewFitsTheWholeContinentAndPlacesPlayerAtTheirLocation(int continent, int width, int height, int maximumZoom)
    {
        var bounds = MinimapLayout.ContinentBounds(continent);
        var viewport = new SizeD(300, 230);
        var center = new MapPoint(width / 2d, height / 2d);
        var player = new MapPoint(width / 4d, height / 4d);
        Assert.Equal(new MapPoint(0, 0), bounds.Min);
        Assert.Equal(new MapPoint(width, height), bounds.Max);
        Assert.Equal(maximumZoom, MinimapLayout.MaximumZoomFor(continent));

        int zoom = MinimapLayout.FitZoom(bounds, viewport, continent);
        var state = MinimapLayout.Build("World", continent == 2 ? MapMode.Wvw : MapMode.Pve, player, 0, zoom,
            viewport, "Day", continentId: continent, viewCenter: center, fitBounds: bounds);

        Assert.InRange(bounds.Width * state.PixelsPerContinentUnit, 1, viewport.Width);
        Assert.InRange(bounds.Height * state.PixelsPerContinentUnit, 1, viewport.Height);
        Assert.Equal(viewport.Width / 2 - width / 4d * state.PixelsPerContinentUnit, state.PlayerScreen.X, 7);
        Assert.Equal(viewport.Height / 2 - height / 4d * state.PixelsPerContinentUnit, state.PlayerScreen.Y, 7);
        Assert.NotEmpty(state.Tiles);
        Assert.All(state.Tiles, tile => Assert.Equal(continent, tile.Key.ContinentId));
        if (continent == 1) Assert.True(state.TilePixels < MinimapLayout.TileSize);
    }

    [Fact]
    public void ZoneFitUsesAvailableHeightAndKeepsTheWvwPlayerOffsetFromItsCenter()
    {
        var zone = new MapRectangle(new MapPoint(12000, 10000), new MapPoint(14048, 14096));
        var viewport = new SizeD(400, 302);
        int zoom = MinimapLayout.FitZoom(zone, viewport, 2);
        Assert.Equal(2, zoom);
        var view = MinimapLayout.Build("Borderlands", MapMode.Wvw, new MapPoint(14048, 10000), 0, zoom,
            viewport, "Night", continentId: 2, viewCenter: new MapPoint(13024, 12048), fitBounds: zone);

        Assert.Equal(new ScreenPoint(264, 23), view.PlayerScreen);
        Assert.Equal(1d / 16, view.PixelsPerContinentUnit);
        Assert.All(view.Tiles, tile => { Assert.Equal(2, tile.Key.Zoom); Assert.Equal(2, tile.Key.ContinentId); });
    }

    [Fact]
    public void MistsAtNativeZoomUsesOnlyLegalEdgeTilesAndItsOwnMovementScale()
    {
        var edge = new MapPoint(16383, 16383);
        var view = MinimapLayout.Build("Borderlands", MapMode.Wvw, edge, 0, 7, new SizeD(600, 600), "Day", continentId: 2);
        Assert.Equal(6, view.Zoom);
        Assert.Equal(1d, view.PixelsPerContinentUnit);
        Assert.Contains(view.Tiles, tile => tile.Key.X == 63 && tile.Key.Y == 63);
        Assert.All(view.Tiles, tile => { Assert.InRange(tile.Key.X, 0, 63); Assert.InRange(tile.Key.Y, 0, 63); });
        var next = new MapPoint(edge.X - 100, edge.Y);
        Assert.True(MinimapRefreshPolicy.ShouldReloadTiles(edge, next, 6, 6, continentId: 2));
        Assert.False(MinimapRefreshPolicy.ShouldReloadTiles(edge, next, 6, 6, continentId: 1));
    }
}
