using System;
using System.Collections.Immutable;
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
using System.Windows.Threading;
using GW2Citadel.Core;
using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;

namespace GW2Citadel;

public sealed class MapOverlayWindow : Window
{
    private readonly HttpClient _api = new() { BaseAddress = new Uri("https://api.guildwars2.com/") };
    private readonly HttpClient _tiles = new();
    private readonly Gw2MapMetadataClient _metadataClient;
    private readonly MapTileCache _tileCache;
    private readonly Canvas _mapCanvas = new() { Background = new SolidColorBrush(Color.FromRgb(14, 20, 28)), ClipToBounds = true };
    private readonly Canvas _visibleMarkerCanvas = new() { ClipToBounds = true };
    private readonly TextBlock _status = MakeText("Waiting for Guild Wars 2 and Mumble Link...", 11, Brushes.White);
    private readonly TextBlock _visibleMarkerStatus = MakeText("VISIBLE MARKERS: PAUSED", 9, Brushes.LightGray, FontWeights.Bold, new Thickness(7, 0, 4, 0));
    private readonly TextBlock _north = MakeCompass("N");
    private readonly TextBlock _east = MakeCompass("E");
    private readonly TextBlock _south = MakeCompass("S");
    private readonly TextBlock _west = MakeCompass("W");
    private readonly Polygon _playerArrow;
    private readonly Polygon _selfCommanderTag;
    private readonly Grid _mapLayer;
    private readonly object _markerStateGate = new();
    private readonly VisibleMarkerDiagnosticSession _diagnosticSession = new();
    private readonly VisibleMarkerMirror _visibleMarkerMirror = new(new WindowsMinimapCapture());
    private readonly CancellationTokenSource _visibleMarkerCancellation = new();
    private readonly Task _visibleMarkerTask;
    private readonly RenderGenerationGate _renderGenerations = new();
    private readonly MarkerPresentationGate _markerPresentations = new();
    private CancellationTokenSource? _renderCancellation;
    private MapMetadata? _metadata;
    private int _mapId;
    private int _zoom = 7;
    private MapPoint _lastRenderedPoint = MapPoint.Invalid;
    private int _lastRenderedZoom = -1;
    private DateTimeOffset _nextTileRefresh = DateTimeOffset.MinValue;
    private MapControlSettings _controls;
    private VisibleMarkerSettings _visibleMarkerSettings;
    private MumbleState _latestMarkerState;
    private volatile bool _markerWindowVisible;
    private bool _visibleMarkerStopped;
    private VisibleMarkerPresentation _visibleMarkerPresentation = new(
        "PAUSED",
        ImmutableArray<VisibleMarkerPresentationItem>.Empty);
    private MinimapViewState? _lastMarkerView;
    private MapControlsWindow? _controlsWindow;
    private readonly Button _eventsButton;
    private readonly Button _viewButton;
    private readonly Border _informationPanel;
    private readonly TextBlock _informationText = MakeText(string.Empty, 11, Brushes.White);
    private readonly WizardVaultDailyClient _dailyClient;
    private readonly WvwApiClient _wvwClient;
    private DateTimeOffset _dailyRefreshAfter = DateTimeOffset.MinValue;
    private bool _dailyLoading;
    private DateTimeOffset _wvwRefreshAfter = DateTimeOffset.MinValue;
    private bool _wvwLoading;
    private WvwAccountContext? _wvwAccount;
    private CompetitiveMapState? _competitiveState;

    public MapOverlayWindow(
        double left,
        double top,
        VisibleMarkerSettings? visibleMarkerSettings = null)
    {
        _visibleMarkerSettings = visibleMarkerSettings ?? new VisibleMarkerSettings();
        _controls = new MapControlSettings { VisibleMarkers = _visibleMarkerSettings };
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
        _wvwClient = new WvwApiClient(_api);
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
        _visibleMarkerStatus.VerticalAlignment = VerticalAlignment.Center;
        toolbar.Children.Add(_visibleMarkerStatus);

        _playerArrow = new Polygon
        {
            Points = new PointCollection([new Point(0, -14), new Point(9, 10), new Point(0, 6), new Point(-9, 10)]),
            Fill = new SolidColorBrush(Color.FromRgb(92, 201, 132)),
            Stroke = Brushes.Black,
            StrokeThickness = 2,
            RenderTransformOrigin = new Point(.5, .5),
            IsHitTestVisible = false
        };

        _selfCommanderTag = new Polygon
        {
            Points = new PointCollection([new Point(0, -15), new Point(12, 0), new Point(0, 15), new Point(-12, 0)]),
            Fill = new SolidColorBrush(Color.FromRgb(255, 54, 201)),
            Stroke = Brushes.Black,
            StrokeThickness = 2,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            ToolTip = "Your active Commander tag (Mumble Link)"
        };

        _mapLayer = new Grid();
        _mapLayer.Children.Add(_mapCanvas);
        Panel.SetZIndex(_visibleMarkerCanvas, 1);
        _mapLayer.Children.Add(_visibleMarkerCanvas);
        _mapLayer.Children.Add(_playerArrow);
        Panel.SetZIndex(_selfCommanderTag, 3);
        _mapLayer.Children.Add(_selfCommanderTag);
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
            Margin = new Thickness(6, 4, 6, 4),
            MaxHeight = 135,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _informationText
            }
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 180 });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(toolbar);
        Grid.SetRow(_mapLayer, 1);
        root.Children.Add(_mapLayer);
        Grid.SetRow(_informationPanel, 2);
        root.Children.Add(_informationPanel);
        Grid.SetRow(_status, 3);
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

        SizeChanged += (_, _) =>
        {
            PositionOverlays();
            _lastRenderedZoom = -1;
            MumbleState state;
            lock (_markerStateGate)
            {
                state = _latestMarkerState;
            }

            if (state.IsConnected)
            {
                StartRender(state);
            }
            else
            {
                RenderVisibleMarkers();
            }
        };
        MouseWheel += (_, e) => { _zoom = Math.Clamp(_zoom + (e.Delta > 0 ? 1 : -1), 0, 7); };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                try { DragMove(); } catch (InvalidOperationException) { }
        };
        IsVisibleChanged += (_, _) =>
        {
            _markerWindowVisible = IsVisible;
            if (!IsVisible)
            {
                CancelRender();
                _markerPresentations.Invalidate();
                ClearVisibleMarkers("PAUSED");
            }
        };
        Closing += (_, _) => StopVisibleMarkerMirror();
        Closed += (_, _) =>
        {
            CancelRender();
            _api.Dispose();
            _tiles.Dispose();
        };
        PositionOverlays();
        _visibleMarkerTask = Task.Run(RunVisibleMarkerLoopAsync);
        _ = _tileCache.PruneAsync(200L * 1024 * 1024, CancellationToken.None);
    }

    public void UpdatePosition(MumbleState state, bool gameRunning)
    {
        state = state.RequireRunningGame(gameRunning);
        bool locationChanged;
        lock (_markerStateGate)
        {
            locationChanged = _latestMarkerState.LocationKey != state.LocationKey;
            _latestMarkerState = state;
            if (locationChanged || !state.IsConnected)
            {
                _markerPresentations.Invalidate();
            }
        }

        _selfCommanderTag.Visibility = SelfCommanderPresentationPolicy.ShouldShow(
            state,
            Volatile.Read(ref _visibleMarkerSettings))
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (!IsVisible) return;
        _ = RefreshInformationAsync();
        if (locationChanged)
        {
            CancelRender();
            _lastMarkerView = null;
            _lastRenderedZoom = -1;
            ClearVisibleMarkers(state.IsConnected ? "CALIBRATING" : "PAUSED");
        }
        if (!state.IsConnected)
        {
            CancelRender();
            _mapCanvas.Children.Clear();
            _lastMarkerView = null;
            ClearVisibleMarkers("PAUSED");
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
                    var movement = new TranslateTransform(
                        (_lastRenderedPoint.X - current.X) * scale,
                        (_lastRenderedPoint.Y - current.Y) * scale);
                    _mapCanvas.RenderTransform = movement;
                    _visibleMarkerCanvas.RenderTransform = movement;
                }
                _status.Text = StatusText(_metadata.Name, current, TyrianClock.GetPhase(DateTimeOffset.UtcNow));
                if (!locationChanged && DateTimeOffset.UtcNow < _nextTileRefresh &&
                    !MinimapRefreshPolicy.ShouldReloadTiles(_lastRenderedPoint, current, _lastRenderedZoom, _zoom)) return;
            }
        }
        StartRender(state);
    }

    private void StartRender(MumbleState state)
    {
        var request = new RenderRequestKey(
            state.LocationKey,
            _zoom,
            Math.Max(1, _mapLayer.ActualWidth),
            Math.Max(1, _mapLayer.ActualHeight));
        if (!_renderGenerations.TryBegin(request, out long generation))
        {
            return;
        }

        _renderCancellation?.Cancel();
        _renderCancellation?.Dispose();
        _renderCancellation = new CancellationTokenSource();
        _ = RenderAsync(state, generation, _renderCancellation.Token);
    }

    private async Task RenderAsync(
        MumbleState state,
        long generation,
        CancellationToken token)
    {
        try
        {
            MapMetadata? metadata = _metadata is { Id: var id } && id == state.MapId
                ? _metadata
                : await _metadataClient.GetMapAsync(state.MapId, token);
            if (!_renderGenerations.IsCurrent(generation))
            {
                return;
            }
            if (metadata is null) { _status.Text = $"Map {state.MapId} - map image unavailable"; return; }
            MapPoint point = MapCoordinateConverter.ToContinent(state.AvatarPosition, metadata);
            if (!point.IsValid) { _status.Text = $"{metadata.Name} - position unavailable"; return; }
            double facing = MapCoordinateConverter.FacingDegrees(state.AvatarFront);
            double viewWidth = Math.Max(1, _mapLayer.ActualWidth);
            double viewHeight = Math.Max(1, _mapLayer.ActualHeight);
            MinimapViewState view = MinimapLayout.Build(
                metadata.Name,
                MapModeClassifier.Classify(metadata),
                point,
                facing,
                _zoom,
                new SizeD(viewWidth, viewHeight),
                TyrianClock.GetPhase(DateTimeOffset.UtcNow),
                metadata.ContinentId,
                metadata.DefaultFloor,
                state.LocationKey);
            var images = new System.Collections.Generic.List<(TilePlacement Placement, string Path)>();
            foreach (TilePlacement tile in view.Tiles)
            {
                string? path = await _tileCache.GetTilePathAsync(tile.Key, token);
                if (path is not null) images.Add((tile, path));
            }
            token.ThrowIfCancellationRequested();
            if (!_renderGenerations.IsCurrent(generation))
            {
                return;
            }

            _metadata = metadata;
            _mapId = state.MapId;
            _mapCanvas.Children.Clear();
            _mapCanvas.RenderTransform = Transform.Identity;
            _visibleMarkerCanvas.RenderTransform = Transform.Identity;
            foreach (var tile in images)
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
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
            _nextTileRefresh = DateTimeOffset.UtcNow.AddMinutes(10);
            _lastMarkerView = view;
            RenderVisibleMarkers();
            _status.Text = StatusText(view.MapName, view.PlayerContinent, view.TyrianPhase);
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) when (_renderGenerations.IsCurrent(generation))
        {
            _status.Text = "Map image unavailable - cached tiles will still work";
        }
        catch (IOException) when (_renderGenerations.IsCurrent(generation))
        {
            _status.Text = "Map cache unavailable";
        }
        finally
        {
            _renderGenerations.Complete(generation);
        }
    }

    private void PositionOverlays()
    {
        _playerArrow.HorizontalAlignment = HorizontalAlignment.Center;
        _playerArrow.VerticalAlignment = VerticalAlignment.Center;
        _selfCommanderTag.HorizontalAlignment = HorizontalAlignment.Center;
        _selfCommanderTag.VerticalAlignment = VerticalAlignment.Center;
        _north.HorizontalAlignment = HorizontalAlignment.Center; _north.VerticalAlignment = VerticalAlignment.Top;
        _south.HorizontalAlignment = HorizontalAlignment.Center; _south.VerticalAlignment = VerticalAlignment.Bottom;
        _east.HorizontalAlignment = HorizontalAlignment.Right; _east.VerticalAlignment = VerticalAlignment.Center;
        _west.HorizontalAlignment = HorizontalAlignment.Left; _west.VerticalAlignment = VerticalAlignment.Center;
    }

    private void CancelRender()
    {
        _renderGenerations.Cancel();
        _renderCancellation?.Cancel();
        _renderCancellation?.Dispose();
        _renderCancellation = null;
    }

    public void OpenControls()
    {
        if (_controlsWindow is { IsVisible: true }) { _controlsWindow.Activate(); return; }
        _controlsWindow = new MapControlsWindow(_controls, ApplyControls, SaveDiagnosticFrameAsync) { Owner = this };
        _controlsWindow.Closed += (_, _) => _controlsWindow = null;
        _controlsWindow.Show();
    }

    public void ToggleMapView() => ApplyControls(_controls with { ViewMode = MapControlSettings.ToggleView(_controls.ViewMode) });

    private void ApplyControls(MapControlSettings settings)
    {
        _controls = settings;
        Volatile.Write(ref _visibleMarkerSettings, settings.VisibleMarkers);
        _zoom = MapControlSettings.ZoomFor(settings.ViewMode);
        _eventsButton.Content = settings.EventsEnabled ? "EVENTS ON" : "EVENTS OFF";
        _viewButton.Content = settings.ViewMode == MapViewMode.Local ? "MAP: LOCAL" : "MAP: WORLD";
        _lastRenderedZoom = -1;
        _dailyRefreshAfter = DateTimeOffset.MinValue;
        PersistVisibleMarkerSettings(settings.VisibleMarkers);
        if (!settings.VisibleMarkers.Enabled)
        {
            ClearVisibleMarkers("PAUSED");
        }
        _ = RefreshInformationAsync();
    }

    public void StopVisibleMarkerMirror()
    {
        if (_visibleMarkerStopped)
        {
            return;
        }

        _markerPresentations.Invalidate();
        _visibleMarkerStopped = true;
        Task diagnosticTask = _diagnosticSession.StopAsync();
        _visibleMarkerCancellation.Cancel();

        try
        {
            _visibleMarkerTask.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            diagnosticTask.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }

        _visibleMarkerMirror.Dispose();
        _diagnosticSession.Dispose();
        _visibleMarkerCancellation.Dispose();
    }

    private async Task RunVisibleMarkerLoopAsync()
    {
        CancellationToken token = _visibleMarkerCancellation.Token;
        while (!token.IsCancellationRequested)
        {
            MumbleLocationKey failedLocation = default;
            try
            {
                MumbleState state;
                lock (_markerStateGate)
                {
                    state = _latestMarkerState;
                }
                failedLocation = state.LocationKey;

                VisibleMarkerSettings settings = Volatile.Read(ref _visibleMarkerSettings);
                VisibleMarkerSettings effectiveSettings = _markerWindowVisible
                    ? settings
                    : settings with { Enabled = false };
                MarkerMirrorSnapshot snapshot = await _visibleMarkerMirror.UpdateAsync(
                    state,
                    effectiveSettings,
                    token,
                    _metadata is { Id: var id } && id == state.MapId ? _metadata : null).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (TryBeginMarkerPresentation(snapshot.LocationKey, out long presentationGeneration))
                {
                    _ = Dispatcher.BeginInvoke(
                        DispatcherPriority.Background,
                        new Action(() =>
                        {
                            if (IsCurrentMarkerPresentation(presentationGeneration, snapshot.LocationKey))
                            {
                                VisibleMarkerSettings currentSettings =
                                    Volatile.Read(ref _visibleMarkerSettings);
                                if (!_markerWindowVisible)
                                {
                                    currentSettings = currentSettings with { Enabled = false };
                                }

                                PresentVisibleMarkerSnapshot(snapshot, currentSettings);
                            }
                        }));
                }
                await Task.Delay(MinimapRefreshPolicy.PositionInterval, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested)
                {
                    if (TryBeginMarkerPresentation(failedLocation, out long presentationGeneration))
                    {
                        _ = Dispatcher.BeginInvoke(
                            DispatcherPriority.Background,
                            new Action(() =>
                            {
                                if (IsCurrentMarkerPresentation(presentationGeneration, failedLocation))
                                {
                                    ClearVisibleMarkers("UNAVAILABLE");
                                }
                            }));
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
                }
            }
        }
    }

    private bool IsCurrentMarkerPresentation(long generation, MumbleLocationKey location)
    {
        if (_visibleMarkerStopped)
        {
            return false;
        }

        MumbleLocationKey activeLocation;
        lock (_markerStateGate)
        {
            activeLocation = _latestMarkerState.LocationKey;
            return activeLocation == location && _markerPresentations.IsCurrent(generation, activeLocation);
        }
    }

    private bool TryBeginMarkerPresentation(MumbleLocationKey location, out long generation)
    {
        lock (_markerStateGate)
        {
            if (_visibleMarkerStopped || _latestMarkerState.LocationKey != location)
            {
                generation = default;
                return false;
            }

            generation = _markerPresentations.Begin(location);
            return true;
        }
    }

    private void PresentVisibleMarkerSnapshot(
        MarkerMirrorSnapshot snapshot,
        VisibleMarkerSettings settings)
    {
        MumbleLocationKey activeLocation;
        lock (_markerStateGate)
        {
            activeLocation = _latestMarkerState.LocationKey;
        }

        _visibleMarkerPresentation = VisibleMarkerPresentationPolicy.Create(
            snapshot,
            settings,
            DateTimeOffset.UtcNow,
            activeLocation);
        UpdateVisibleMarkerStatus(_visibleMarkerPresentation.StatusText);
        RenderVisibleMarkers();
    }

    private void ClearVisibleMarkers(string status)
    {
        _visibleMarkerPresentation = new VisibleMarkerPresentation(
            status,
            ImmutableArray<VisibleMarkerPresentationItem>.Empty);
        _visibleMarkerCanvas.Children.Clear();
        UpdateVisibleMarkerStatus(status);
    }

    private void UpdateVisibleMarkerStatus(string status)
    {
        _visibleMarkerStatus.Text = $"VISIBLE MARKERS: {status}";
        _visibleMarkerStatus.Foreground = status switch
        {
            "READY" => new SolidColorBrush(Color.FromRgb(92, 201, 132)),
            "CALIBRATING" => new SolidColorBrush(Color.FromRgb(230, 185, 92)),
            "UNAVAILABLE" => new SolidColorBrush(Color.FromRgb(217, 90, 90)),
            _ => Brushes.LightGray
        };
    }

    private void RenderVisibleMarkers()
    {
        _visibleMarkerCanvas.Children.Clear();
        if (_visibleMarkerPresentation.StatusText != "READY" ||
            _lastMarkerView is not { } view ||
            _visibleMarkerPresentation.LocationKey != view.LocationKey)
        {
            return;
        }

        double scale = Math.Pow(2, view.Zoom - MinimapLayout.MaximumZoom);
        foreach (VisibleMarkerPresentationItem marker in _visibleMarkerPresentation.Markers)
        {
            if (!marker.Position.IsValid)
            {
                continue;
            }

            FrameworkElement icon = CreateVisibleMarkerIcon(marker);
            double x = view.PlayerScreen.X + ((marker.Position.X - view.PlayerContinent.X) * scale);
            double y = view.PlayerScreen.Y + ((marker.Position.Y - view.PlayerContinent.Y) * scale);
            Canvas.SetLeft(icon, x - (icon.Width / 2d));
            Canvas.SetTop(icon, y - (icon.Height / 2d));
            _visibleMarkerCanvas.Children.Add(icon);
        }
    }

    private static FrameworkElement CreateVisibleMarkerIcon(VisibleMarkerPresentationItem marker)
    {
        var fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(marker.ColorHex));
        fill.Freeze();
        Shape icon = marker.Kind switch
        {
            MarkerKind.Commander => new Polygon
            {
                Points = new PointCollection([
                    new Point(7, 0), new Point(14, 7),
                    new Point(7, 14), new Point(0, 7)])
            },
            MarkerKind.PartyAndSquad => new Ellipse(),
            MarkerKind.TeamRed or MarkerKind.TeamGreen or MarkerKind.TeamBlue => new Ellipse(),
            MarkerKind.Mentor => new Polygon
            {
                Points = new PointCollection([
                    new Point(7, 0), new Point(9, 5), new Point(14, 5),
                    new Point(10, 8), new Point(12, 14), new Point(7, 10),
                    new Point(2, 14), new Point(4, 8), new Point(0, 5),
                    new Point(5, 5)])
            },
            _ => new Rectangle()
        };
        icon.Width = 14;
        icon.Height = 14;
        icon.Fill = fill;
        icon.Stroke = Brushes.Black;
        icon.StrokeThickness = 1.5;
        icon.ToolTip = marker.Tooltip;
        return icon;
    }

    private void PersistVisibleMarkerSettings(VisibleMarkerSettings settings)
    {
        try
        {
            CitadelSettings current = SettingsStore.LoadOrCreate();
            if (current.VisibleMarkers != settings)
            {
                SettingsStore.Save(current with { VisibleMarkers = settings });
            }
        }
        catch (IOException)
        {
            _visibleMarkerStatus.ToolTip = "Visible marker settings could not be saved.";
        }
        catch (UnauthorizedAccessException)
        {
            _visibleMarkerStatus.ToolTip = "Visible marker settings could not be saved.";
        }
    }

    private Task SaveDiagnosticFrameAsync()
    {
        if (_visibleMarkerStopped)
        {
            return Task.CompletedTask;
        }

        string destination = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GW2Citadel",
            "Diagnostics",
            $"visible-minimap-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}.png");
        try
        {
            return _diagnosticSession.RunAsync(
                confirm: () => MessageBox.Show(
                    this,
                    VisibleMarkerDiagnosticPolicy.ConfirmationText(destination),
                    "Confirm cropped minimap diagnostic",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No) == MessageBoxResult.Yes,
                capture: token => SaveDiagnosticFrameCoreAsync(destination, token));
        }
        catch (Exception exception)
        {
            PostDiagnosticMessage("Cropped minimap not saved", exception.Message);
            return Task.CompletedTask;
        }
    }

    private async Task SaveDiagnosticFrameCoreAsync(
        string destination,
        CancellationToken lifetimeToken)
    {
        CancellationTokenSource? diagnosticCancellation = null;
        WindowsMinimapCapture? capture = null;
        try
        {
            lifetimeToken.ThrowIfCancellationRequested();
            _visibleMarkerStatus.Text = "VISIBLE MARKERS: DIAGNOSTIC ARMED";
            diagnosticCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
            diagnosticCancellation.CancelAfter(TimeSpan.FromSeconds(10));
            capture = new WindowsMinimapCapture();
            while (true)
            {
                MumbleState state;
                lock (_markerStateGate)
                {
                    state = _latestMarkerState;
                }

                MinimapCaptureResult result = await capture.CaptureAsync(
                    state,
                    diagnosticCancellation.Token).ConfigureAwait(false);
                if (result is { Status: MinimapCaptureStatus.Captured, Frame: { } frame })
                {
                    SaveCroppedFrame(frame, destination);
                    PostDiagnosticMessage(
                        "Cropped minimap saved",
                        $"Saved one cropped minimap frame to:{Environment.NewLine}{destination}");
                    return;
                }

                await Task.Delay(
                    TimeSpan.FromMilliseconds(200),
                    diagnosticCancellation.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!lifetimeToken.IsCancellationRequested)
        {
            PostDiagnosticMessage(
                "Cropped minimap not saved",
                "No frame was written. Focus Guild Wars 2 and try the diagnostic again.");
        }
        catch (IOException exception)
        {
            PostDiagnosticMessage("Cropped minimap not saved", exception.Message);
        }
        catch (UnauthorizedAccessException exception)
        {
            PostDiagnosticMessage("Cropped minimap not saved", exception.Message);
        }
        catch (Exception exception)
        {
            PostDiagnosticMessage("Cropped minimap not saved", exception.Message);
        }
        finally
        {
            capture?.Dispose();
            diagnosticCancellation?.Dispose();
        }
    }

    private static void SaveCroppedFrame(PixelFrame frame, string destination)
    {
        string? directory = System.IO.Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        int stride = checked(frame.Width * sizeof(uint));
        uint[] pixels = frame.Pixels.ToArray();
        BitmapSource bitmap = BitmapSource.Create(
            frame.Width,
            frame.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(output);
    }

    private void PostDiagnosticMessage(string title, string message)
    {
        if (_visibleMarkerStopped)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(() =>
            {
                if (!_visibleMarkerStopped)
                {
                    MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }));
    }

    private async Task RefreshInformationAsync()
    {
        bool isWvw = _metadata is not null && MapModeClassifier.Classify(_metadata) == MapMode.Wvw;
        if (!isWvw && _competitiveState is not null)
        {
            _competitiveState = null;
            _wvwAccount = null;
            _wvwRefreshAfter = DateTimeOffset.MinValue;
            ApplyCompetitiveTeamAppearance(CompetitiveTeam.None);
        }
        if (!_controls.EventsEnabled && !_controls.DailiesEnabled && !isWvw)
        {
            _informationPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var lines = new System.Collections.Generic.List<string>();
        if (isWvw)
        {
            string? key = CredentialStore.Load();
            if (string.IsNullOrWhiteSpace(key))
            {
                lines.Add("WORLD VS. WORLD");
                lines.Add("Add your Guild Wars 2 API key under API & Tools to show world, rank, match, scores, and objectives.");
            }
            else if (_wvwLoading)
            {
                lines.Add("WORLD VS. WORLD");
                lines.Add("Loading official match status...");
            }
            else if (DateTimeOffset.UtcNow >= _wvwRefreshAfter)
            {
                _wvwLoading = true;
                _informationText.Text = string.Join(Environment.NewLine, lines);
                _informationPanel.Visibility = Visibility.Visible;
                try
                {
                    _wvwAccount = await _wvwClient.LoadAccountContextAsync(key, CancellationToken.None);
                    _competitiveState = await _wvwClient.LoadMatchAsync(_wvwAccount, CancellationToken.None);
                    ApplyCompetitiveTeamAppearance(_competitiveState.AssignedTeam);
                    lines.AddRange(WvwStatusFormatter.Format(_wvwAccount, _competitiveState));
                    _wvwRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(20);
                }
                catch (HttpRequestException)
                {
                    lines.Add("WORLD VS. WORLD");
                    lines.Add("Official match status is temporarily unavailable. Existing map data remains unchanged.");
                    _wvwRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(20);
                }
                catch (JsonException)
                {
                    lines.Add("WORLD VS. WORLD");
                    lines.Add("ArenaNet returned match data this preview could not read.");
                    _wvwRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(20);
                }
                finally { _wvwLoading = false; }
            }
            else if (_wvwAccount is not null && _competitiveState is not null)
            {
                lines.AddRange(WvwStatusFormatter.Format(_wvwAccount, _competitiveState));
            }
        }

        if (_controls.EventsEnabled)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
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

    private void ApplyCompetitiveTeamAppearance(CompetitiveTeam team)
    {
        _playerArrow.Fill = new SolidColorBrush(team switch
        {
            CompetitiveTeam.Red => Color.FromRgb(232, 70, 70),
            CompetitiveTeam.Green => Color.FromRgb(64, 214, 129),
            CompetitiveTeam.Blue => Color.FromRgb(74, 145, 255),
            _ => Color.FromRgb(92, 201, 132)
        });
        _playerArrow.ToolTip = team == CompetitiveTeam.None
            ? "Your current position"
            : $"Your current position - {WvwStatusFormatter.TeamName(team)} team";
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

public readonly record struct VisibleMarkerPresentationItem(
    MarkerKind Kind,
    MapPoint Position,
    string ColorHex,
    string Tooltip);

public sealed record VisibleMarkerPresentation
{
    public VisibleMarkerPresentation(
        string statusText,
        ImmutableArray<VisibleMarkerPresentationItem> markers)
        : this(statusText, default, markers)
    {
    }

    public VisibleMarkerPresentation(
        string statusText,
        MumbleLocationKey locationKey,
        ImmutableArray<VisibleMarkerPresentationItem> markers)
    {
        StatusText = statusText;
        LocationKey = locationKey;
        Markers = markers.IsDefault
            ? ImmutableArray<VisibleMarkerPresentationItem>.Empty
            : markers;
    }

    public string StatusText { get; }
    public MumbleLocationKey LocationKey { get; }
    public ImmutableArray<VisibleMarkerPresentationItem> Markers { get; }
}

public static class VisibleMarkerPresentationPolicy
{
    private static readonly TimeSpan MaximumSnapshotAge = TimeSpan.FromSeconds(1);

    public static VisibleMarkerPresentation Create(
        MarkerMirrorSnapshot snapshot,
        VisibleMarkerSettings settings,
        DateTimeOffset now) =>
        Create(snapshot, settings, now, snapshot.LocationKey);

    public static VisibleMarkerPresentation Create(
        MarkerMirrorSnapshot snapshot,
        VisibleMarkerSettings settings,
        DateTimeOffset now,
        MumbleLocationKey activeLocation)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return Empty(MarkerMirrorStatus.Paused, activeLocation);
        }

        if (snapshot.LocationKey != activeLocation)
        {
            return Empty(MarkerMirrorStatus.Paused, activeLocation);
        }

        if (snapshot.Status != MarkerMirrorStatus.Ready)
        {
            return Empty(snapshot.Status, activeLocation);
        }

        if (now >= snapshot.Timestamp && now - snapshot.Timestamp > MaximumSnapshotAge)
        {
            return Empty(MarkerMirrorStatus.Paused, activeLocation);
        }

        var markers = ImmutableArray.CreateBuilder<VisibleMarkerPresentationItem>();
        foreach (MirroredMarker marker in snapshot.Markers)
        {
            if (!IsEnabled(marker.Kind, settings))
            {
                continue;
            }

            markers.Add(new VisibleMarkerPresentationItem(
                marker.Kind,
                marker.Position,
                ColorFor(marker.Kind),
                $"{LabelFor(marker.Kind)} - VISIBLE / APPROXIMATE"));
        }

        return new VisibleMarkerPresentation("READY", activeLocation, markers.ToImmutable());
    }

    private static VisibleMarkerPresentation Empty(
        MarkerMirrorStatus status,
        MumbleLocationKey locationKey) =>
        new(StatusFor(status), locationKey, ImmutableArray<VisibleMarkerPresentationItem>.Empty);

    private static bool IsEnabled(MarkerKind kind, VisibleMarkerSettings settings) => kind switch
    {
        MarkerKind.Commander => settings.Commanders,
        MarkerKind.PartyAndSquad => settings.PartyAndSquad,
        MarkerKind.Mentor => settings.Mentors,
        MarkerKind.SquadMarker => settings.SquadMarkers,
        MarkerKind.TeamRed or MarkerKind.TeamGreen or MarkerKind.TeamBlue => settings.PartyAndSquad,
        _ => false
    };

    private static string ColorFor(MarkerKind kind) => kind switch
    {
        MarkerKind.Commander => "#FF36C9",
        MarkerKind.PartyAndSquad => "#28E8A2",
        MarkerKind.Mentor => "#FFC12B",
        MarkerKind.SquadMarker => "#3F78FF",
        MarkerKind.TeamRed => "#E84646",
        MarkerKind.TeamGreen => "#40D681",
        MarkerKind.TeamBlue => "#4A91FF",
        _ => "#5CC984"
    };

    private static string LabelFor(MarkerKind kind) => kind switch
    {
        MarkerKind.Commander => "Commander tag",
        MarkerKind.PartyAndSquad => "Party / squad member",
        MarkerKind.Mentor => "Mentor tag",
        MarkerKind.SquadMarker => "Squad map marker",
        MarkerKind.TeamRed => "Red team marker",
        MarkerKind.TeamGreen => "Green team marker",
        MarkerKind.TeamBlue => "Blue team marker",
        _ => "Friendly marker"
    };

    private static string StatusFor(MarkerMirrorStatus status) => status switch
    {
        MarkerMirrorStatus.Ready => "READY",
        MarkerMirrorStatus.Calibrating => "CALIBRATING",
        MarkerMirrorStatus.Paused => "PAUSED",
        _ => "UNAVAILABLE"
    };
}

public static class VisibleMarkerDiagnosticPolicy
{
    public static string ConfirmationText(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        return $"Save one cropped Guild Wars 2 minimap frame?{Environment.NewLine}{Environment.NewLine}" +
            $"Exact destination:{Environment.NewLine}{destination}{Environment.NewLine}{Environment.NewLine}" +
            "No full-screen image, chat, account name, or API key is collected. " +
            "After choosing Yes, focus Guild Wars 2 within 10 seconds so the cropped minimap can be captured.";
    }
}

public sealed class VisibleMarkerDiagnosticSession : IDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private TaskCompletionSource? _current;
    private DiagnosticPhase _phase;
    private bool _stopping;
    private bool _disposed;

    public Task RunAsync(
        Func<bool> confirm,
        Func<CancellationToken, Task> capture)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(capture);

        TaskCompletionSource completion;
        lock (_gate)
        {
            if (_stopping || _disposed)
            {
                return Task.CompletedTask;
            }

            if (_current is not null)
            {
                return _current.Task;
            }

            completion = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _current = completion;
            _phase = DiagnosticPhase.Confirming;
        }

        bool confirmed;
        try
        {
            confirmed = confirm();
        }
        catch (Exception exception)
        {
            Finish(completion, exception);
            return completion.Task;
        }

        if (!confirmed)
        {
            Finish(completion);
            return completion.Task;
        }

        CancellationToken token = default;
        bool mayCapture;
        lock (_gate)
        {
            mayCapture = ReferenceEquals(_current, completion) &&
                !_stopping &&
                !_disposed;
            if (mayCapture)
            {
                _phase = DiagnosticPhase.Capturing;
                token = _lifetime.Token;
            }
        }

        if (!mayCapture)
        {
            Finish(completion);
            return completion.Task;
        }

        Task captureTask;
        try
        {
            captureTask = capture(token) ??
                throw new InvalidOperationException("Diagnostic capture returned no task.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Finish(completion);
            return completion.Task;
        }
        catch (Exception exception)
        {
            Finish(completion, exception);
            return completion.Task;
        }

        _ = ObserveCaptureAsync(captureTask, completion, token);
        return completion.Task;
    }

    public Task StopAsync()
    {
        Task waitForCapture;
        bool cancel;
        lock (_gate)
        {
            if (_disposed)
            {
                return Task.CompletedTask;
            }

            cancel = !_stopping;
            _stopping = true;
            waitForCapture = _phase == DiagnosticPhase.Capturing && _current is not null
                ? _current.Task
                : Task.CompletedTask;
        }

        if (cancel)
        {
            _lifetime.Cancel();
        }

        return waitForCapture;
    }

    public void Dispose()
    {
        Task waitForCapture = StopAsync();
        try
        {
            waitForCapture.GetAwaiter().GetResult();
        }
        finally
        {
            bool disposeLifetime;
            lock (_gate)
            {
                disposeLifetime = !_disposed;
                _disposed = true;
            }

            if (disposeLifetime)
            {
                _lifetime.Dispose();
            }
        }
    }

    private async Task ObserveCaptureAsync(
        Task capture,
        TaskCompletionSource completion,
        CancellationToken token)
    {
        try
        {
            await capture.ConfigureAwait(false);
            Finish(completion);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Finish(completion);
        }
        catch (Exception exception)
        {
            Finish(completion, exception);
        }
    }

    private void Finish(
        TaskCompletionSource completion,
        Exception? exception = null)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_current, completion))
            {
                _current = null;
                _phase = DiagnosticPhase.None;
            }
        }

        if (exception is null)
        {
            completion.TrySetResult();
        }
        else
        {
            completion.TrySetException(exception);
        }
    }

    private enum DiagnosticPhase
    {
        None,
        Confirming,
        Capturing
    }
}
