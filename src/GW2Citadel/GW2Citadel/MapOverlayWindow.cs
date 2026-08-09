using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GW2Citadel.Core;
using GW2Citadel.Map;

namespace GW2Citadel;

public sealed class MapOverlayWindow : Window
{
    private readonly HttpClient _api = new() { BaseAddress = new Uri("https://api.guildwars2.com/") };
    private readonly HttpClient _tiles = new();
    private readonly Gw2MapMetadataClient _metadataClient;
    private readonly MapTileCache _tileCache;
    private readonly Canvas _mapCanvas = new() { Background = new SolidColorBrush(Color.FromRgb(14, 20, 28)), ClipToBounds = true };
    private readonly TextBlock _status = MakeText("Waiting for Guild Wars 2 and Mumble Link...", 11, Brushes.White);
    private readonly TextBlock _north = MakeCompass("N");
    private readonly TextBlock _east = MakeCompass("E");
    private readonly TextBlock _south = MakeCompass("S");
    private readonly TextBlock _west = MakeCompass("W");
    private readonly Polygon _playerArrow;
    private readonly Grid _mapLayer;
    private CancellationTokenSource? _renderCancellation;
    private MapMetadata? _metadata;
    private int _mapId;
    private int _zoom = 7;
    private bool _rendering;
    private MapPoint _lastRenderedPoint = MapPoint.Invalid;
    private int _lastRenderedZoom = -1;

    public MapOverlayWindow(double left, double top)
    {
        Title = "GW2Citadel Native Minimap";
        Width = 420;
        Height = 420;
        MinWidth = 280;
        MinHeight = 280;
        MaxWidth = 700;
        MaxHeight = 700;
        Left = left;
        Top = top;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        AllowsTransparency = true;
        Background = Brushes.Transparent;

        _metadataClient = new Gw2MapMetadataClient(_api);
        string cacheRoot = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel", "MapCache");
        _tileCache = new MapTileCache(_tiles, cacheRoot);

        _playerArrow = new Polygon
        {
            Points = new PointCollection([new Point(0, -14), new Point(9, 10), new Point(0, 6), new Point(-9, 10)]),
            Fill = new SolidColorBrush(Color.FromRgb(92, 201, 132)),
            Stroke = Brushes.Black,
            StrokeThickness = 2,
            RenderTransformOrigin = new Point(.5, .5),
            IsHitTestVisible = false
        };

        _mapLayer = new Grid();
        _mapLayer.Children.Add(_mapCanvas);
        _mapLayer.Children.Add(_playerArrow);
        _mapLayer.Children.Add(_north);
        _mapLayer.Children.Add(_east);
        _mapLayer.Children.Add(_south);
        _mapLayer.Children.Add(_west);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(_mapLayer);
        Grid.SetRow(_status, 1);
        _status.Background = new SolidColorBrush(Color.FromArgb(235, 22, 28, 37));
        _status.Padding = new Thickness(8, 5, 8, 5);
        root.Children.Add(_status);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 22, 28, 37)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            ClipToBounds = true,
            Child = root
        };

        SizeChanged += (_, _) => PositionOverlays();
        MouseWheel += (_, e) => { _zoom = Math.Clamp(_zoom + (e.Delta > 0 ? 1 : -1), 0, 7); };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                try { DragMove(); } catch (InvalidOperationException) { }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelRender(); };
        Closed += (_, _) =>
        {
            CancelRender();
            _api.Dispose();
            _tiles.Dispose();
        };
        PositionOverlays();
        _ = _tileCache.PruneAsync(200L * 1024 * 1024, CancellationToken.None);
    }

    public void UpdatePosition(MumbleState state, bool gameRunning)
    {
        if (!IsVisible) return;
        if (!state.IsConnected)
        {
            CancelRender();
            _mapCanvas.Children.Clear();
            _status.Text = gameRunning ? "Guild Wars 2 detected - waiting for Mumble Link" : "Waiting for Guild Wars 2 and Mumble Link";
            return;
        }
        double facing = MapCoordinateConverter.FacingDegrees(state.AvatarFront);
        _playerArrow.RenderTransform = new RotateTransform(facing);
        if (_metadata is not null && _mapId == state.MapId)
        {
            MapPoint current = MapCoordinateConverter.ToContinent(state.AvatarPosition, _metadata);
            if (current.IsValid)
            {
                if (_lastRenderedPoint.IsValid)
                {
                    double scale = Math.Pow(2, _zoom - MinimapLayout.MaximumZoom);
                    _mapCanvas.RenderTransform = new TranslateTransform(
                        (_lastRenderedPoint.X - current.X) * scale,
                        (_lastRenderedPoint.Y - current.Y) * scale);
                }
                _status.Text = $"{_metadata.Name}  |  {current.X:0}, {current.Y:0}  |  Zoom {_zoom}  |  {TyrianClock.GetPhase(DateTimeOffset.UtcNow)}";
                if (!MinimapRefreshPolicy.ShouldReloadTiles(_lastRenderedPoint, current, _lastRenderedZoom, _zoom)) return;
            }
        }
        if (_rendering) return;
        _renderCancellation = new CancellationTokenSource();
        _rendering = true;
        _ = RenderAsync(state, _renderCancellation.Token);
    }

    private async Task RenderAsync(MumbleState state, CancellationToken token)
    {
        try
        {
            if (_metadata is null || _mapId != state.MapId)
            {
                _mapId = state.MapId;
                _metadata = await _metadataClient.GetMapAsync(state.MapId, token);
            }
            if (_metadata is null) { _status.Text = $"Map {state.MapId} - map image unavailable"; return; }
            MapPoint point = MapCoordinateConverter.ToContinent(state.AvatarPosition, _metadata);
            if (!point.IsValid) { _status.Text = $"{_metadata.Name} - position unavailable"; return; }
            double facing = MapCoordinateConverter.FacingDegrees(state.AvatarFront);
            double viewWidth = Math.Max(1, _mapLayer.ActualWidth);
            double viewHeight = Math.Max(1, _mapLayer.ActualHeight);
            MinimapViewState view = MinimapLayout.Build(_metadata.Name, MapModeClassifier.Classify(_metadata), point, facing, _zoom, new SizeD(viewWidth, viewHeight), TyrianClock.GetPhase(DateTimeOffset.UtcNow), _metadata.ContinentId, _metadata.DefaultFloor);
            var images = new System.Collections.Generic.List<(TilePlacement Placement, string Path)>();
            foreach (TilePlacement tile in view.Tiles)
            {
                string? path = await _tileCache.GetTilePathAsync(tile.Key, token);
                if (path is not null) images.Add((tile, path));
            }
            token.ThrowIfCancellationRequested();
            _mapCanvas.Children.Clear();
            _mapCanvas.RenderTransform = Transform.Identity;
            foreach (var tile in images)
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(tile.Path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                var image = new Image { Source = bitmap, Width = 256, Height = 256, Stretch = Stretch.Fill, IsHitTestVisible = false };
                Canvas.SetLeft(image, tile.Placement.Left);
                Canvas.SetTop(image, tile.Placement.Top);
                _mapCanvas.Children.Add(image);
            }
            _playerArrow.RenderTransform = new RotateTransform(view.FacingDegrees);
            _lastRenderedPoint = view.PlayerContinent;
            _lastRenderedZoom = view.Zoom;
            _status.Text = $"{view.MapName}  |  {view.PlayerContinent.X:0}, {view.PlayerContinent.Y:0}  |  Zoom {view.Zoom}  |  {view.TyrianPhase}";
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) { _status.Text = "Map image unavailable - cached tiles will still work"; }
        catch (IOException) { _status.Text = "Map cache unavailable"; }
        finally { _rendering = false; }
    }

    private void PositionOverlays()
    {
        _playerArrow.HorizontalAlignment = HorizontalAlignment.Center;
        _playerArrow.VerticalAlignment = VerticalAlignment.Center;
        _north.HorizontalAlignment = HorizontalAlignment.Center; _north.VerticalAlignment = VerticalAlignment.Top;
        _south.HorizontalAlignment = HorizontalAlignment.Center; _south.VerticalAlignment = VerticalAlignment.Bottom;
        _east.HorizontalAlignment = HorizontalAlignment.Right; _east.VerticalAlignment = VerticalAlignment.Center;
        _west.HorizontalAlignment = HorizontalAlignment.Left; _west.VerticalAlignment = VerticalAlignment.Center;
    }

    private void CancelRender()
    {
        _renderCancellation?.Cancel();
        _renderCancellation?.Dispose();
        _renderCancellation = null;
        _rendering = false;
    }

    private static TextBlock MakeCompass(string text) => MakeText(text, 13, new SolidColorBrush(Color.FromRgb(230, 185, 92)), FontWeights.Bold, new Thickness(8));
    private static TextBlock MakeText(string text, double size, Brush color, FontWeight? weight = null, Thickness? margin = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeights.Normal,
        Margin = margin ?? new Thickness(0),
        IsHitTestVisible = false
    };
}
