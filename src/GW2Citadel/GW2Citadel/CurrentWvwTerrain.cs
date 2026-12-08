using System;
using System.Windows;
using System.Windows.Media;
using GW2Citadel.Map;

namespace GW2Citadel;

internal sealed class CurrentWvwTerrain : FrameworkElement
{
    private WvwTerrainArtwork? _art;
    private MinimapViewState? _view;

    public CurrentWvwTerrain()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public void SetView(WvwTerrainArtwork? artwork, MinimapViewState? view)
    {
        if (view?.Mode != MapMode.Wvw || artwork?.Source.MapId != view.LocationKey.MapId)
            artwork = null;
        else if (view.Tiles.Count > 0 && view.Tiles[0].Key is not { ContinentId: 2, Floor: 3 })
            artwork = null;
        if (ReferenceEquals(artwork, _art) && ReferenceEquals(view, _view)) return;
        _art = artwork;
        _view = view;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (_art is null || _view is null) return;
        double scale = _view.PixelsPerContinentUnit;
        if (!double.IsFinite(scale) || scale <= 0) return;
        var bounds = _art.Source.Bounds;
        double left = _view.PlayerScreen.X + (bounds.Min.X - _view.PlayerContinent.X) * scale;
        double top = _view.PlayerScreen.Y + (bounds.Min.Y - _view.PlayerContinent.Y) * scale;
        context.DrawImage(_art.Image, new Rect(left, top, bounds.Width * scale, bounds.Height * scale));
    }
}
