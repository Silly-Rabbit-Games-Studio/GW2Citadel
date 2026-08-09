using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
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
    private MapControlSettings _controls = new();
    private MapControlsWindow? _controlsWindow;
    private readonly Button _eventsButton;
    private readonly Button _viewButton;
    private readonly Border _informationPanel;
    private readonly TextBlock _informationText = MakeText(string.Empty, 11, Brushes.White);
    private readonly WizardVaultDailyClient _dailyClient;
    private DateTimeOffset _dailyRefreshAfter = DateTimeOffset.MinValue;
    private bool _dailyLoading;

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
        _dailyClient = new WizardVaultDailyClient(_api);
        string cacheRoot = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GW2Citadel", "MapCache");
        _tileCache = new MapTileCache(_tiles, cacheRoot);

        _eventsButton = SmallButton("EVENTS OFF");
        _eventsButton.Click += (_, _) => ApplyControls(_controls with { EventsEnabled = !_controls.EventsEnabled });
        _viewButton = SmallButton("MAP: LOCAL");
        _viewButton.Click += (_, _) =>
        {
            MapViewMode mode = MapControlSettings.ToggleView(_controls.ViewMode);
            ApplyControls(_controls with { ViewMode = mode });
        };
        var layersButton = SmallButton("LAYERS");
        layersButton.Click += (_, _) => OpenControls();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromArgb(235, 22, 28, 37)) };
        toolbar.Children.Add(_eventsButton);
        toolbar.Children.Add(_viewButton);
        toolbar.Children.Add(layersButton);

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
        _informationText.TextWrapping = TextWrapping.Wrap;
        _informationPanel = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(220, 22, 28, 37)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(180, 230, 185, 92)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8),
            Margin = new Thickness(8),
            MaxWidth = 270,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            Child = _informationText
        };
        _mapLayer.Children.Add(_informationPanel);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(toolbar);
        Grid.SetRow(_mapLayer, 1);
        root.Children.Add(_mapLayer);
        Grid.SetRow(_status, 2);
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
        _ = RefreshInformationAsync();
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
                _status.Text = StatusText(_metadata.Name, current, TyrianClock.GetPhase(DateTimeOffset.UtcNow));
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
            _status.Text = StatusText(view.MapName, view.PlayerContinent, view.TyrianPhase);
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

    public void OpenControls()
    {
        if (_controlsWindow is { IsVisible: true }) { _controlsWindow.Activate(); return; }
        _controlsWindow = new MapControlsWindow(_controls, ApplyControls) { Owner = this };
        _controlsWindow.Closed += (_, _) => _controlsWindow = null;
        _controlsWindow.Show();
    }

    public void ToggleMapView() => ApplyControls(_controls with { ViewMode = MapControlSettings.ToggleView(_controls.ViewMode) });

    private void ApplyControls(MapControlSettings settings)
    {
        _controls = settings;
        _zoom = MapControlSettings.ZoomFor(settings.ViewMode);
        _eventsButton.Content = settings.EventsEnabled ? "EVENTS ON" : "EVENTS OFF";
        _viewButton.Content = settings.ViewMode == MapViewMode.Local ? "MAP: LOCAL" : "MAP: WORLD";
        _lastRenderedZoom = -1;
        _dailyRefreshAfter = DateTimeOffset.MinValue;
        _ = RefreshInformationAsync();
    }

    private async Task RefreshInformationAsync()
    {
        if (!_controls.EventsEnabled && !_controls.DailiesEnabled)
        {
            _informationPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var lines = new System.Collections.Generic.List<string>();
        if (_controls.EventsEnabled)
        {
            lines.Add("EVENTS");
            lines.Add("Reviewed schedule entries will appear here. Live PvE instance state is not available from the public API.");
        }

        if (_controls.DailiesEnabled)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
            lines.Add("DAILIES");
            string? key = CredentialStore.Load();
            if (string.IsNullOrWhiteSpace(key))
            {
                lines.Add("Add your Guild Wars 2 API key under API & Tools.");
            }
            else if (_dailyLoading)
            {
                lines.Add("Loading daily objectives...");
            }
            else if (DateTimeOffset.UtcNow >= _dailyRefreshAfter)
            {
                _dailyLoading = true;
                _informationText.Text = string.Join(Environment.NewLine, lines);
                _informationPanel.Visibility = Visibility.Visible;
                try
                {
                    WizardVaultDaily daily = await _dailyClient.GetAsync(key, CancellationToken.None);
                    lines[^1] = $"Daily progress: {daily.MetaCurrent}/{daily.MetaComplete}";
                    foreach (WizardVaultObjective objective in daily.Objectives)
                    {
                        string mark = objective.Claimed ? "✓" : "•";
                        lines.Add($"{mark} {objective.Title}  {objective.ProgressCurrent}/{objective.ProgressComplete}");
                    }
                    _dailyRefreshAfter = DateTimeOffset.UtcNow.AddMinutes(1);
                }
                catch (HttpRequestException)
                {
                    lines.Add("Daily objectives are unavailable. Check the API key permissions and connection.");
                    _dailyRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(30);
                }
                catch (JsonException)
                {
                    lines.Add("The daily response could not be read.");
                    _dailyRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(30);
                }
                finally { _dailyLoading = false; }
            }
            else
            {
                return;
            }
        }

        _informationText.Text = string.Join(Environment.NewLine, lines);
        _informationPanel.Visibility = Visibility.Visible;
    }

    private string StatusText(string mapName, MapPoint point, string phase)
    {
        string events = _controls.EventsEnabled ? "  |  Events: schedule unavailable" : string.Empty;
        return $"{mapName}  |  {point.X:0}, {point.Y:0}  |  Zoom {_zoom}  |  {phase}{events}";
    }

    private static TextBlock MakeCompass(string text) => MakeText(text, 13, new SolidColorBrush(Color.FromRgb(230, 185, 92)), FontWeights.Bold, new Thickness(8));
    private static Button SmallButton(string text) => new() { Content = text, Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(2), FontSize = 10 };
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
