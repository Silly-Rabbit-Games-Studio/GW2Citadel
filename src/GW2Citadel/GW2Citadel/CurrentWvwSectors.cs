using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using GW2Citadel.Map;

namespace GW2Citadel;

internal sealed class CurrentWvwSectors : FrameworkElement
{
    private static readonly Brush Outline = FrozenBrush(192, 131, 165, 162);
    private static readonly Brush[] Fills =
    [
        FrozenBrush(95, 49, 78, 83),
        FrozenBrush(95, 58, 80, 71),
        FrozenBrush(95, 60, 73, 88)
    ];

    private readonly List<(StreamGeometry Shape, Brush Fill)> _shapes = new();
    private WvwSectorMap? _map;
    private MinimapViewState? _view;
    private double _scale;
    private Pen? _pen;

    public CurrentWvwSectors()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void SetView(WvwSectorMap? geometry, MinimapViewState? view)
    {
        if (view is null || view.Mode != MapMode.Wvw || geometry?.MapId != view.LocationKey.MapId)
            geometry = null;
        else if (geometry is not null && view.Tiles.Count > 0)
        {
            var tile = view.Tiles[0].Key;
            if (tile.Floor != geometry.Floor || tile.ContinentId != geometry.ContinentId) geometry = null;
        }
        if (ReferenceEquals(_view, view) && ReferenceEquals(_map, geometry)) return;
        _view = view;
        if (!ReferenceEquals(_map, geometry))
        {
            _map = geometry;
            _shapes.Clear();
            if (geometry is not null)
            {
                foreach (var sector in geometry.Sectors)
                {
                    if (sector.Ring.Count < 3) continue;
                    var shape = new StreamGeometry();
                    using (var path = shape.Open())
                    {
                        var first = sector.Ring[0];
                        path.BeginFigure(new Point(first.X, first.Y), true, true);
                        for (int index = 1; index < sector.Ring.Count; index++)
                        {
                            var point = sector.Ring[index];
                            path.LineTo(new Point(point.X, point.Y), true, false);
                        }
                    }
                    shape.Freeze();
                    _shapes.Add((shape, Fills[sector.Id % Fills.Length]));
                }
            }
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (_view is null || _shapes.Count == 0) return;
        double scale = _view.PixelsPerContinentUnit;
        if (!double.IsFinite(scale) || scale <= 0) return;
        if (_scale != scale || _pen is null)
        {
            _scale = scale;
            _pen = new Pen(Outline, 1.15 / scale) { LineJoin = PenLineJoin.Round };
            _pen.Freeze();
        }
        double left = _view.PlayerScreen.X - _view.PlayerContinent.X * scale;
        double top = _view.PlayerScreen.Y - _view.PlayerContinent.Y * scale;
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, left, top));
        foreach (var (shape, fill) in _shapes)
            drawing.DrawGeometry(fill, _pen, shape);
        drawing.Pop();
    }

    private static Brush FrozenBrush(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }
}
