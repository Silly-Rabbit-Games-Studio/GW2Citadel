using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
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
    private readonly HttpClient _tiles = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly Gw2MapMetadataClient _metadataClient;
    private readonly MapTileCache _tileCache;
    private readonly Canvas _mapCanvas = new() { Background = new SolidColorBrush(Color.FromRgb(14, 20, 28)), ClipToBounds = true };
    private readonly CurrentWvwTerrain _terrainLayer = new();
    private readonly WvwTerrainClient _terrainClient;
    private WvwTerrainArtwork? _terrain;
    private CancellationTokenSource? _terrainRequest;
    private DateTimeOffset _nextTerrain;
    private readonly CurrentWvwSectors _sectorLayer = new();
    private readonly WvwSectorGeometryClient _sectorClient;
    private WvwSectorMap? _sectors;
    private CancellationTokenSource? _sectorRequest;
    private DateTimeOffset _nextSectors;
    private readonly Canvas _visibleMarkerCanvas = new() { ClipToBounds = true };
    private readonly Canvas _objectiveCanvas = new() { ClipToBounds = true };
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
    private bool _userChoseView;
    private MapPoint _lastRenderedPoint = MapPoint.Invalid;
    private int _lastRenderedZoom = -1;
    private DateTimeOffset _nextTileRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _nextMetadataRefresh;
    private DateTimeOffset _retryTilesAfter;
    private bool _missingTiles;
    private uint _metadataBuild;
    private MapControlSettings _controls;
    private VisibleMarkerSettings _visibleMarkerSettings;
    private MumbleState _latestMarkerState;
    private Func<MumbleState>? _readFollowPosition;
    private bool _followGameRunning;
    private uint _lastFollowTick;
    private volatile bool _markerWindowVisible;
    private bool _visibleMarkerStopped;
    private VisibleMarkerPresentation _visibleMarkerPresentation = new(
        "PAUSED",
        ImmutableArray<VisibleMarkerPresentationItem>.Empty);
    private MinimapViewState? _lastMarkerView;
    private MapControlsWindow? _controlsWindow;
    private readonly Button _eventsButton;
    private readonly Button _viewButton;
    private readonly Button _followTeamButton;
    private int _followTeamId;
    private ContextMenu? _openTeamMenu;
    private readonly Border _informationPanel;
    private readonly TextBlock _informationText = MakeText(string.Empty, 11, Brushes.White);
    private readonly WizardVaultDailyClient _dailyClient;
    private readonly WvwApiClient _wvwClient;
    private DateTimeOffset _dailyRefreshAfter = DateTimeOffset.MinValue;
    private bool _dailyLoading;
    private DateTimeOffset _wvwRefreshAfter = DateTimeOffset.MinValue;
    private CancellationTokenSource? _wvwRequest;
    private string _wvwStatus = "";
    private DateTimeOffset _nextInformationRefresh;
    private WvwAccountContext? _wvwAccount;
    private CompetitiveMapState? _competitiveState;

    public MapOverlayWindow(
        double left,
        double top,
        VisibleMarkerSettings? visibleMarkerSettings = null,
        int wvwFollowTeamId = 0)
    {
        _visibleMarkerSettings = visibleMarkerSettings ?? new VisibleMarkerSettings();
        _followTeamId = Math.Max(0, wvwFollowTeamId);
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
        _sectorClient = new WvwSectorGeometryClient(_api);
        _terrainClient = new WvwTerrainClient(_tiles);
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
        var zoomOut = SmallButton("−");
        zoomOut.ToolTip = "Zoom out (or mouse wheel)";
        zoomOut.Click += (_, _) => ZoomBy(-1);
        var zoomIn = SmallButton("+");
        zoomIn.ToolTip = "Zoom in (or mouse wheel)";
        zoomIn.Click += (_, _) => ZoomBy(1);
        toolbar.Children.Add(zoomOut);
        toolbar.Children.Add(zoomIn);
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

        _mapLayer = new Grid { ClipToBounds = true };
        _mapLayer.Children.Add(_mapCanvas);
        _mapLayer.Children.Add(_terrainLayer);
        _mapLayer.Children.Add(_sectorLayer);
        _mapLayer.Children.Add(_objectiveCanvas);
        Panel.SetZIndex(_visibleMarkerCanvas, 1);
        _mapLayer.Children.Add(_visibleMarkerCanvas);
        Panel.SetZIndex(_playerArrow, 2);
        _mapLayer.Children.Add(_playerArrow);
        Panel.SetZIndex(_selfCommanderTag, 3);
        _mapLayer.Children.Add(_selfCommanderTag);
        _mapLayer.Children.Add(_north);
        _mapLayer.Children.Add(_east);
        _mapLayer.Children.Add(_south);
        _mapLayer.Children.Add(_west);
        _informationText.TextWrapping = TextWrapping.Wrap;
        var information = new StackPanel();
        _followTeamButton = SmallButton("Follow a WvW team");
        _followTeamButton.Visibility = Visibility.Collapsed;
        _followTeamButton.HorizontalAlignment = HorizontalAlignment.Left;
        _followTeamButton.Click += async (_, _) => await ShowPublicTeamMenuAsync();
        information.Children.Add(_followTeamButton);
        information.Children.Add(_informationText);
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
                Content = information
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
        // Wheel anywhere over the map, including WvW artwork and objective icons.
        _mapLayer.PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta == 0) return;
            ZoomBy(Math.Sign(e.Delta));
            e.Handled = true;
        };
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
                ClearSectors();
                ResetWvw();
                _markerPresentations.Invalidate();
                ClearVisibleMarkers("PAUSED");
            }
        };
        Closing += (_, _) => StopVisibleMarkerMirror();
        Closed += (_, _) =>
        {
            CancelRender();
            ClearSectors();
            ResetWvw();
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
        if (locationChanged || (state.IsConnected && _metadataBuild != 0 && state.BuildId != 0 && state.BuildId != _metadataBuild))
        {
            CancelRender();
            ClearSectors();
            ResetWvw();
            _mapCanvas.Children.Clear();
            _lastRenderedPoint = MapPoint.Invalid;
            _metadata = null;
            _metadataBuild = state.BuildId;
            _retryTilesAfter = DateTimeOffset.MinValue;
            _nextInformationRefresh = DateTimeOffset.MinValue;
            _lastMarkerView = null;
            _lastRenderedZoom = -1;
            ClearVisibleMarkers(state.IsConnected ? "CALIBRATING" : "PAUSED");
        }
        if (!IsVisible) return;
        if (!state.IsConnected)
        {
            CancelRender();
            _mapCanvas.Children.Clear();
            _lastMarkerView = null;
            ClearVisibleMarkers("PAUSED");
            _status.Text = gameRunning ? "Guild Wars 2 detected - waiting for Mumble Link" : "Waiting for Guild Wars 2 and Mumble Link";
            _informationPanel.Visibility = Visibility.Collapsed;
            return;
        }
        if (DateTimeOffset.UtcNow >= _nextInformationRefresh)
        {
            _nextInformationRefresh = DateTimeOffset.UtcNow.AddSeconds(1);
            _ = RefreshInformationAsync();
            if (_metadata is not null && _lastMarkerView is { Mode: MapMode.Wvw } activeView)
            {
                StartSectorRead(_metadata, activeView.LocationKey);
                StartTerrainRead(_metadata, activeView.LocationKey);
            }
        }
        _followGameRunning = gameRunning;
        double facing = MapCoordinateConverter.FacingDegrees(state.AvatarFront);
        _playerArrow.RenderTransform = new RotateTransform(facing);
        if (_metadata is not null && _mapId == state.MapId)
        {
            MapPoint current = MapCoordinateConverter.ToContinent(state.AvatarPosition, _metadata);
            if (current.IsValid)
            {
                MoveMapTo(current, facing);
                _status.Text = MapStatus(_metadata.Name, current);
                if (!locationChanged && DateTimeOffset.UtcNow < _nextTileRefresh &&
                    DateTimeOffset.UtcNow < _nextMetadataRefresh &&
                    _lastRenderedZoom == _zoom && (_controls.ViewMode != MapViewMode.Local ||
                    !MinimapRefreshPolicy.ShouldReloadTiles(_lastRenderedPoint, current, _lastRenderedZoom, _zoom, _metadata.ContinentId))) return;
            }
        }
        if (DateTimeOffset.UtcNow >= _retryTilesAfter) StartRender(state);
    }

    /// <summary>
    /// Lets the map follow the player on every rendered frame instead of only on the
    /// 100 ms status loop, so it keeps up with the game's own minimap. The reader is
    /// only asked for the player's position; tile loading still runs on the slow loop.
    /// </summary>
    public void AttachLiveFollow(Func<MumbleState> readPosition)
    {
        _readFollowPosition = readPosition;
        CompositionTarget.Rendering += FollowOnFrame;
        Closed += (_, _) => CompositionTarget.Rendering -= FollowOnFrame;
    }

    private void FollowOnFrame(object? sender, EventArgs e)
    {
        if (_readFollowPosition is null || !_followGameRunning || !IsVisible) return;
        MumbleState state = _readFollowPosition();
        if (!MinimapRefreshPolicy.ShouldFollowFrame(state, _latestMarkerState, _lastFollowTick)) return;
        _lastFollowTick = state.UiTick;
        if (_metadata is null || _mapId != state.MapId) return;
        MapPoint current = MapCoordinateConverter.ToContinent(state.AvatarPosition, _metadata);
        if (!current.IsValid) return;
        MoveMapTo(current, MapCoordinateConverter.FacingDegrees(state.AvatarFront));
    }

    private void MoveMapTo(MapPoint current, double facing)
    {
        if (!_lastRenderedPoint.IsValid || _lastMarkerView is not { } drawn)
        {
            _playerArrow.RenderTransform = new RotateTransform(facing);
            return;
        }
        double dx = (current.X - drawn.PlayerContinent.X) * drawn.PixelsPerContinentUnit;
        double dy = (current.Y - drawn.PlayerContinent.Y) * drawn.PixelsPerContinentUnit;
        bool follow = _controls.ViewMode == MapViewMode.Local;
        var movement = follow ? new TranslateTransform(-dx, -dy) : Transform.Identity;
        _mapCanvas.RenderTransform = movement;
        _terrainLayer.RenderTransform = movement;
        _sectorLayer.RenderTransform = movement;
        _objectiveCanvas.RenderTransform = movement;
        _visibleMarkerCanvas.RenderTransform = movement;
        PositionPlayer(drawn, facing, follow ? 0 : dx, follow ? 0 : dy);
    }

    /// <summary>
    /// Zooms around the player. Zooming out past the whole-zone view (for example a full
    /// WvW borderland) switches back to the zone overview instead of stopping.
    /// </summary>
    private void ZoomBy(int step)
    {
        if (step == 0) return;
        int zoom = _lastMarkerView?.Zoom ?? _zoom;
        int next = Math.Clamp(zoom + step, 0, MaximumLocalZoom());
        _userChoseView = true;
        if (step < 0 && _controls.ViewMode == MapViewMode.Local &&
            _metadata is { } metadata && next < MinimapLayout.FitZoom(
                metadata.ContinentRect, new SizeD(Math.Max(1, _mapLayer.ActualWidth), Math.Max(1, _mapLayer.ActualHeight)),
                metadata.ContinentId))
        {
            _controls = _controls with { ViewMode = MapViewMode.Zone };
            _viewButton.Content = "MAP: ZONE";
        }
        else if (step > 0 || _controls.ViewMode == MapViewMode.Local)
        {
            if (_controls.ViewMode != MapViewMode.Local)
                next = Math.Clamp(zoom + 1, 0, MaximumLocalZoom());
            _controls = _controls with { ViewMode = MapViewMode.Local };
            _viewButton.Content = "MAP: LOCAL";
        }
        else
        {
            return; // already showing the whole zone or world
        }
        CancelRender();
        _zoom = next;
        _lastRenderedZoom = -1;
        StartRender(_latestMarkerState);
    }

    private void StartRender(MumbleState state)
    {
        if (!IsVisible || !state.IsConnected) return;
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
            var cached = _metadata is { Id: var id } && id == state.MapId ? _metadata : null;
            bool refreshMetadata = cached == null || DateTimeOffset.UtcNow >= _nextMetadataRefresh;
            MapMetadata? metadata = cached;
            if (refreshMetadata)
            {
                metadata = await _metadataClient.GetMapAsync(state.MapId, token) ?? cached;
            }
            if (!_renderGenerations.IsCurrent(generation))
            {
                return;
            }
            if (metadata is null)
            {
                _retryTilesAfter = DateTimeOffset.UtcNow.AddSeconds(15);
                _status.Text = $"Map {state.MapId} - waiting for ArenaNet map data";
                return;
            }
            MapPoint point = MapCoordinateConverter.ToContinent(state.AvatarPosition, metadata);
            if (!point.IsValid) { _status.Text = $"{metadata.Name} - position unavailable"; return; }
            double facing = MapCoordinateConverter.FacingDegrees(state.AvatarFront);
            double viewWidth = Math.Max(1, _mapLayer.ActualWidth);
            double viewHeight = Math.Max(1, _mapLayer.ActualHeight);
            var viewport = new SizeD(viewWidth, viewHeight);
            var mode = MapModeClassifier.Classify(metadata);
            if (!_userChoseView)
            {
                _controls = _controls with { ViewMode = mode == MapMode.Wvw ? MapViewMode.Zone : MapViewMode.Local };
                _viewButton.Content = $"MAP: {_controls.ViewMode.ToString().ToUpperInvariant()}";
            }
            MapRectangle? overview = _controls.ViewMode switch
            {
                MapViewMode.Zone => metadata.ContinentRect,
                MapViewMode.World => MinimapLayout.ContinentBounds(metadata.ContinentId),
                _ => null
            };
            MapPoint? viewCenter = null;
            if (overview is { } bounds)
            {
                _zoom = MinimapLayout.FitZoom(bounds, viewport, metadata.ContinentId);
                viewCenter = new MapPoint((bounds.Min.X + bounds.Max.X) / 2, (bounds.Min.Y + bounds.Max.Y) / 2);
            }
            else
            {
                _zoom = Math.Min(_zoom, MinimapLayout.MaximumZoomFor(metadata.ContinentId));
            }
            MinimapViewState view = MinimapLayout.Build(
                metadata.Name,
                mode,
                point,
                facing,
                _zoom,
                viewport,
                TyrianClock.GetPhase(DateTimeOffset.UtcNow),
                metadata.ContinentId,
                metadata.DefaultFloor,
                state.LocationKey,
                viewCenter, overview);

            _metadata = metadata;
            _mapId = state.MapId;
            _metadataBuild = state.BuildId;
            if (refreshMetadata) _nextMetadataRefresh = DateTimeOffset.UtcNow.AddMinutes(10);
            if (refreshMetadata && cached != metadata) ClearTerrain();
            if (mode == MapMode.Wvw)
            {
                if (_lastMarkerView == null)
                {
                    _lastMarkerView = view;
                    _missingTiles = true;
                    PositionPlayer(view, facing, 0, 0);
                    DrawSectors();
                    RenderWvwObjectives();
                }
                StartSectorRead(metadata, state.LocationKey);
                StartTerrainRead(metadata, state.LocationKey);
                _ = RefreshInformationAsync();
            }
            bool useArtwork = mode == MapMode.Wvw && _controls.ViewMode != MapViewMode.World &&
                _terrain?.Source.MapId == metadata.Id;
            var tiles = useArtwork ? Enumerable.Empty<TilePlacement>() : view.Tiles;
            var images = await Task.WhenAll(tiles.Select(async tile =>
                (Placement: tile, Path: await _tileCache.GetTilePathAsync(tile.Key, token, state.BuildId))));
            token.ThrowIfCancellationRequested();
            if (!_renderGenerations.IsCurrent(generation)) return;
            _mapCanvas.Children.Clear();
            _mapCanvas.RenderTransform = Transform.Identity;
            _terrainLayer.RenderTransform = Transform.Identity;
            _sectorLayer.RenderTransform = Transform.Identity;
            _objectiveCanvas.RenderTransform = Transform.Identity;
            _visibleMarkerCanvas.RenderTransform = Transform.Identity;
            foreach (var tile in images)
            {
                if (tile.Path == null) continue;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(tile.Path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                var image = new Image { Source = bitmap, Width = view.TilePixels, Height = view.TilePixels, Stretch = Stretch.Fill, IsHitTestVisible = false };
                Canvas.SetLeft(image, tile.Placement.Left);
                Canvas.SetTop(image, tile.Placement.Top);
                _mapCanvas.Children.Add(image);
            }
            PositionPlayer(view, view.FacingDegrees, 0, 0);
            _lastRenderedPoint = view.PlayerContinent;
            _lastRenderedZoom = view.Zoom;
            _missingTiles = !useArtwork && (images.Length == 0 || images.Any(tile => tile.Path == null));
            _nextTileRefresh = _missingTiles ? DateTimeOffset.UtcNow.AddSeconds(15) : DateTimeOffset.UtcNow.AddMinutes(10);
            _lastMarkerView = view;
            DrawSectors();
            RenderWvwObjectives();
            RenderVisibleMarkers();
            _status.Text = MapStatus(view.MapName, view.PlayerContinent);
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) when (_renderGenerations.IsCurrent(generation))
        {
            _retryTilesAfter = DateTimeOffset.UtcNow.AddSeconds(15);
            _status.Text = "Map image unavailable - cached tiles will still work";
        }
        catch (IOException) when (_renderGenerations.IsCurrent(generation))
        {
            _retryTilesAfter = DateTimeOffset.UtcNow.AddSeconds(15);
            _status.Text = "Map cache unavailable";
        }
        catch (JsonException) when (_renderGenerations.IsCurrent(generation))
        {
            _retryTilesAfter = DateTimeOffset.UtcNow.AddSeconds(15);
            _status.Text = "Waiting for readable map data from ArenaNet";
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

    private int MaximumLocalZoom() => MinimapLayout.MaximumZoomFor(_metadata?.ContinentId ?? 1);

    private void PositionPlayer(MinimapViewState view, double facing, double dx, double dy)
    {
        var offset = new TranslateTransform(view.PlayerScreen.X + dx - _mapLayer.ActualWidth / 2,
            view.PlayerScreen.Y + dy - _mapLayer.ActualHeight / 2);
        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(facing));
        transform.Children.Add(offset);
        _playerArrow.RenderTransform = transform;
        _selfCommanderTag.RenderTransform = offset;
    }

    private string MapStatus(string name, MapPoint point)
    {
        string text = StatusText(name, point, TyrianClock.GetPhase(DateTimeOffset.UtcNow));
        if (ShowTerrain) return text + "  |  Terrain: " + _terrain!.Source.Credit;
        if (ShowSectorOverview) return text + "  |  Live sectors · terrain " +
            (_terrainRequest != null ? "loading" : "unavailable");
        if (!_missingTiles) return text;
        return text + (_sectors == null ? "  |  Terrain tiles unavailable" : "  |  Partial terrain • current sector outlines");
    }

    private void CancelRender()
    {
        _renderGenerations.Cancel();
        _renderCancellation?.Cancel();
        _renderCancellation?.Dispose();
        _renderCancellation = null;
    }

    private void ClearSectors()
    {
        ClearTerrain();
        _sectorRequest?.Cancel();
        _sectorRequest = null;
        _sectors = null;
        _mapCanvas.Visibility = Visibility.Visible;
        _nextSectors = DateTimeOffset.MinValue;
        _sectorLayer.SetView(null, null);
    }

    private void ClearTerrain()
    {
        _terrainRequest?.Cancel();
        _terrainRequest = null;
        _terrain = null;
        _nextTerrain = DateTimeOffset.MinValue;
        _terrainLayer.SetView(null, null);
        _terrainLayer.RenderTransform = Transform.Identity;
    }

    private void StartTerrainRead(MapMetadata map, MumbleLocationKey location)
    {
        if (_controls.ViewMode == MapViewMode.World || _terrainRequest != null || DateTimeOffset.UtcNow < _nextTerrain)
            return;
        var source = WvwTerrainSource.ForMap(map);
        _nextTerrain = DateTimeOffset.UtcNow.AddMinutes(10);
        if (source == null) return;
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _terrainRequest = request;
        _ = LoadTerrainAsync(source, location, request);
    }

    private async Task LoadTerrainAsync(WvwTerrainSource source, MumbleLocationKey location, CancellationTokenSource request)
    {
        try
        {
            var art = await _terrainClient.LoadAsync(source, request.Token);
            if (_terrainRequest != request || location != _latestMarkerState.LocationKey) return;
            _terrain = art;
            DrawSectors();
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException
            or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
        {
            if (_terrainRequest == request)
            {
                _terrain = null;
                DrawSectors();
            }
        }
        finally
        {
            if (_terrainRequest == request)
            {
                _terrainRequest = null;
                if (_terrain == null)
                {
                    _nextTerrain = DateTimeOffset.UtcNow.AddMinutes(1);
                    _nextTileRefresh = DateTimeOffset.MinValue;
                }
            }
            request.Dispose();
        }
    }

    private void StartSectorRead(MapMetadata map, MumbleLocationKey location)
    {
        if (_sectorRequest != null || DateTimeOffset.UtcNow < _nextSectors) return;
        var request = new CancellationTokenSource();
        _sectorRequest = request;
        _ = LoadSectorsAsync(map, location, request);
    }

    private async Task LoadSectorsAsync(MapMetadata map, MumbleLocationKey location, CancellationTokenSource request)
    {
        try
        {
            var sectors = await _sectorClient.LoadAsync(map, request.Token);
            if (request != _sectorRequest || location != _latestMarkerState.LocationKey) return;
            if (sectors != null) _sectors = sectors;
            _nextSectors = DateTimeOffset.UtcNow.AddSeconds(sectors == null ? 30 : 600);
            DrawSectors();
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or JsonException or IOException)
        {
            if (request == _sectorRequest) _nextSectors = DateTimeOffset.UtcNow.AddSeconds(30);
        }
        finally
        {
            if (request == _sectorRequest) _sectorRequest = null;
            request.Dispose();
        }
    }

    private bool ShowSectorOverview => _controls.ViewMode == MapViewMode.Zone &&
        _sectors is { Sectors.Count: > 0 } map && _lastMarkerView is { Mode: MapMode.Wvw } view &&
        map.MapId == view.LocationKey.MapId;

    private bool ShowTerrain => _controls.ViewMode != MapViewMode.World && _terrain != null &&
        _lastMarkerView is { Mode: MapMode.Wvw } view && _terrain.Source.MapId == view.LocationKey.MapId;

    private void DrawSectors()
    {
        bool terrain = ShowTerrain;
        _terrainLayer.SetView(terrain ? _terrain : null, _lastMarkerView);
        bool show = _missingTiles || _controls.ViewMode == MapViewMode.Zone;
        _sectorLayer.SetView(show ? _sectors : null, _lastMarkerView);
        _sectorLayer.Opacity = terrain ? 0.65 : 1;
        _mapCanvas.Visibility = terrain || ShowSectorOverview ? Visibility.Hidden : Visibility.Visible;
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
        bool viewChanged = _controls.ViewMode != settings.ViewMode;
        if (viewChanged)
        {
            _userChoseView = true;
            CancelRender();
        }
        _controls = settings;
        Volatile.Write(ref _visibleMarkerSettings, settings.VisibleMarkers);
        if (viewChanged && settings.ViewMode == MapViewMode.Local) _zoom = MaximumLocalZoom();
        _eventsButton.Content = settings.EventsEnabled ? "EVENTS ON" : "EVENTS OFF";
        _viewButton.Content = $"MAP: {settings.ViewMode.ToString().ToUpperInvariant()}";
        _lastRenderedZoom = -1;
        _dailyRefreshAfter = DateTimeOffset.MinValue;
        PersistVisibleMarkerSettings(settings.VisibleMarkers);
        if (!settings.VisibleMarkers.Enabled)
        {
            ClearVisibleMarkers("PAUSED");
        }
        _ = RefreshInformationAsync();
        RenderWvwObjectives();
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

        double scale = view.PixelsPerContinentUnit;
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

    private string _dailyStatus = "";
    private CompetitiveMapState? _drawnObjectives;
    private MinimapViewState? _objectiveView;

    private async Task RefreshInformationAsync()
    {
        if (!IsVisible || _visibleMarkerStopped || !_latestMarkerState.IsConnected) return;
        bool isWvw = _metadata is { } map && map.Id == _latestMarkerState.MapId && MapModeClassifier.Classify(map) == MapMode.Wvw;
        if (!isWvw && (_wvwRequest != null || _competitiveState != null || _wvwStatus.Length != 0))
            ResetWvw();
        RenderWvwObjectives();

        var now = DateTimeOffset.UtcNow;
        Task wvw = isWvw && _wvwRequest == null && now >= _wvwRefreshAfter
            ? LoadWvwAsync(_latestMarkerState.LocationKey) : Task.CompletedTask;
        Task dailies = _controls.DailiesEnabled && !_dailyLoading && now >= _dailyRefreshAfter
            ? LoadDailiesAsync() : Task.CompletedTask;
        var pending = Task.WhenAll(wvw, dailies);
        if (!pending.IsCompleted) UpdateInformationText();
        await pending;
        UpdateInformationText();
    }

    private void UpdateInformationText()
    {
        if (!IsVisible || _visibleMarkerStopped || !_latestMarkerState.IsConnected) return;
        var sections = new System.Collections.Generic.List<string>();
        _followTeamButton.Visibility = _wvwStatus.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        string teamLabel = _followTeamId > 0
            ? $"Following {WvwApiClient.TeamName(_followTeamId)} · Change team" : "Follow a WvW team";
        if (!Equals(_followTeamButton.Content, teamLabel)) _followTeamButton.Content = teamLabel;
        if (_wvwStatus.Length != 0) sections.Add(_wvwStatus);
        if (_controls.EventsEnabled)
            sections.Add("EVENTS\nReviewed schedule entries will appear here. Live PvE instance state is not available from the public API.");
        if (_controls.DailiesEnabled)
            sections.Add("DAILIES\n" + _dailyStatus);

        string text = string.Join("\n\n", sections);
        if (_informationText.Text != text) _informationText.Text = text;
        _informationPanel.Visibility = sections.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task LoadDailiesAsync()
    {
        _dailyLoading = true;
        try
        {
            string? key = CredentialStore.Load();
            if (string.IsNullOrWhiteSpace(key))
            {
                _dailyStatus = "Add your Guild Wars 2 API key under API & Tools.";
                _dailyRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(30);
                return;
            }
            if (_dailyStatus.Length == 0) _dailyStatus = "Loading daily objectives...";
            var daily = await _dailyClient.GetAsync(key, CancellationToken.None);
            var lines = new System.Collections.Generic.List<string> { $"Daily progress {daily.MetaCurrent}/{daily.MetaComplete}" };
            foreach (var objective in daily.Objectives)
                lines.Add($"{(objective.Claimed ? "✓" : "•")} {objective.Title}  {objective.ProgressCurrent}/{objective.ProgressComplete}");
            _dailyStatus = string.Join(Environment.NewLine, lines);
            _dailyRefreshAfter = DateTimeOffset.UtcNow.AddMinutes(1);
        }
        catch (Exception error) when (IsMapDataUnavailable(error))
        {
            _dailyStatus = "Daily objectives are unavailable. Check the API key permissions and connection.";
            _dailyRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(30);
        }
        finally { _dailyLoading = false; }
    }

    private async Task LoadWvwAsync(MumbleLocationKey location)
    {
        using var request = new CancellationTokenSource();
        _wvwRequest = request;
        if (_wvwStatus.Length == 0) _wvwStatus = "WORLD VS. WORLD\nLoading objectives for this map...";
        try
        {
            WvwAccountContext? account = null;
            CompetitiveMapState state;
            if (_followTeamId > 0)
                state = await _wvwClient.LoadMapForTeamAsync(location.MapId, _followTeamId, request.Token);
            else
            {
                try
                {
                    string? key = CredentialStore.Load();
                    if (!string.IsNullOrWhiteSpace(key))
                        account = await _wvwClient.LoadAccountContextAsync(key, request.Token);
                }
                catch (Exception error) when (!request.IsCancellationRequested && IsMapDataUnavailable(error))
                {
                    // Public objective locations are available even when account lookup fails.
                }
                request.Token.ThrowIfCancellationRequested();
                state = await _wvwClient.LoadMapAsync(location.MapId, account, request.Token);
            }
            if (!Current() || state.MapId != location.MapId) return;
            _wvwAccount = account;
            _competitiveState = state;
            _wvwStatus = string.Join(Environment.NewLine, WvwStatusFormatter.Format(_wvwAccount, state));
            ApplyCompetitiveTeamAppearance(account != null && state.HasLiveOwnership ? state.AssignedTeam : CompetitiveTeam.None);
            RenderWvwObjectives();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (IsMapDataUnavailable(error))
        {
            if (!Current()) return;
            _competitiveState = null;
            _wvwAccount = null;
            _wvwStatus = "WORLD VS. WORLD\nObjective data is temporarily unavailable.";
            ApplyCompetitiveTeamAppearance(CompetitiveTeam.None);
            RenderWvwObjectives();
        }
        finally
        {
            if (ReferenceEquals(_wvwRequest, request))
            {
                _wvwRequest = null;
                _wvwRefreshAfter = DateTimeOffset.UtcNow.AddSeconds(20);
            }
        }

        bool Current() => ReferenceEquals(_wvwRequest, request) && !request.IsCancellationRequested &&
            IsVisible && !_visibleMarkerStopped && _latestMarkerState.IsConnected &&
            _latestMarkerState.LocationKey == location && _metadata?.Id == location.MapId;
    }

    private static bool IsMapDataUnavailable(Exception error) => error is HttpRequestException or JsonException or
        OperationCanceledException or InvalidOperationException or FormatException or System.Collections.Generic.KeyNotFoundException or IOException;

    private async Task ShowPublicTeamMenuAsync()
    {
        if (_openTeamMenu is { IsOpen: true }) return;
        var menu = new ContextMenu
        {
            PlacementTarget = _followTeamButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        _openTeamMenu = menu;
        menu.Closed += (_, _) => { if (ReferenceEquals(_openTeamMenu, menu)) _openTeamMenu = null; };
        menu.Items.Add(TeamOption(0, "Use my account or show objective locations only"));
        menu.Items.Add(new Separator());
        var loading = new MenuItem { Header = "Loading public WvW matches...", IsEnabled = false };
        menu.Items.Add(loading);
        using var request = new CancellationTokenSource();
        RoutedEventHandler closed = (_, _) => request.Cancel();
        menu.Closed += closed;
        menu.IsOpen = true;
        try
        {
            var choices = await _wvwClient.LoadMatchChoicesAsync(request.Token);
            if (!menu.IsOpen || request.IsCancellationRequested) return;
            if (choices.Count == 0)
            {
                loading.Header = "No public matches available. Reopen to retry.";
                return;
            }
            menu.Items.Remove(loading);
            foreach (var choice in choices)
                menu.Items.Add(MatchMenu(choice));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (IsMapDataUnavailable(error))
        {
            loading.Header = "Public matches unavailable. Reopen to retry.";
        }
        finally { menu.Closed -= closed; }
    }

    private MenuItem MatchMenu(WvwMatchChoice match)
    {
        var item = new MenuItem { Header = match.DisplayName };
        item.Items.Add(TeamOption(match.RedTeamId, $"Red · {match.RedTeamName}"));
        item.Items.Add(TeamOption(match.BlueTeamId, $"Blue · {match.BlueTeamName}"));
        item.Items.Add(TeamOption(match.GreenTeamId, $"Green · {match.GreenTeamName}"));
        return item;
    }

    private MenuItem TeamOption(int team, string label)
    {
        var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _followTeamId == team };
        item.Click += (_, _) => SelectPublicTeam(team);
        return item;
    }

    private void SelectPublicTeam(int team)
    {
        if (_followTeamId == team) return;
        _followTeamId = team;
        try
        {
            var current = SettingsStore.LoadOrCreate();
            SettingsStore.Save(current with { WvwFollowTeamId = team });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show(this, "Citadel will follow this team for this session. The selection could not be saved.",
                "WvW team", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        ResetWvw();
        _ = RefreshInformationAsync();
    }

    private void ResetWvw()
    {
        if (_openTeamMenu is { IsOpen: true } menu) menu.IsOpen = false;
        var previous = _wvwRequest;
        _wvwRequest = null;
        previous?.Cancel();
        _wvwRefreshAfter = DateTimeOffset.MinValue;
        _wvwAccount = null;
        _competitiveState = null;
        _wvwStatus = "";
        _drawnObjectives = null;
        _objectiveView = null;
        _objectiveCanvas.Children.Clear();
        _objectiveCanvas.Visibility = Visibility.Collapsed;
        ApplyCompetitiveTeamAppearance(CompetitiveTeam.None);
    }

    private void RenderWvwObjectives()
    {
        if (!_controls.WvwObjectivesEnabled || _competitiveState is not { } state ||
            _lastMarkerView is not { Mode: MapMode.Wvw } view || state.MapId != view.LocationKey.MapId ||
            view.LocationKey != _latestMarkerState.LocationKey || !_latestMarkerState.IsConnected)
        {
            _objectiveCanvas.Visibility = Visibility.Collapsed;
            return;
        }
        _objectiveCanvas.Visibility = Visibility.Visible;
        if (ReferenceEquals(view, _objectiveView) && ReferenceEquals(state, _drawnObjectives)) return;
        if (!ReferenceEquals(state, _drawnObjectives))
        {
            _objectiveCanvas.Children.Clear();
            foreach (var objective in state.Objectives)
            {
                if (objective.MapId != 0 && objective.MapId != state.MapId) continue;
                if (objective.Position is { IsValid: true } point)
                    _objectiveCanvas.Children.Add(CreateObjectiveIcon(objective, point, state.HasLiveOwnership));
            }
            _drawnObjectives = state;
        }
        foreach (FrameworkElement icon in _objectiveCanvas.Children)
        {
            var point = (MapPoint)icon.Tag;
            Canvas.SetLeft(icon, view.PlayerScreen.X + (point.X - view.PlayerContinent.X) * view.PixelsPerContinentUnit - icon.Width / 2);
            Canvas.SetTop(icon, view.PlayerScreen.Y + (point.Y - view.PlayerContinent.Y) * view.PixelsPerContinentUnit - icon.Height / 2);
        }
        _objectiveView = view;
    }

    private static Border CreateObjectiveIcon(WvwObjectiveState objective, MapPoint position, bool live)
    {
        var owner = live ? objective.Owner : CompetitiveTeam.None;
        Brush color = owner switch
        {
            CompetitiveTeam.Red => Brushes.Salmon,
            CompetitiveTeam.Green => Brushes.LightGreen,
            CompetitiveTeam.Blue => Brushes.LightSkyBlue,
            _ => Brushes.LightGray
        };
        string symbol = objective.Type switch
        {
            "Camp" => "C", "Tower" => "T", "Keep" => "K", "Castle" => "Cs", "Ruins" => "R",
            "Spawn" => "S", "Mercenary" => "M", "Resource" => "Su", _ => "•"
        };
        string ownership = !live ? "Ownership unavailable" : owner == CompetitiveTeam.None ? "Neutral" : WvwStatusFormatter.TeamName(owner);
        var label = MakeText(symbol, 10, color, FontWeights.Bold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Width = 19, Height = 17,
            CornerRadius = new CornerRadius(objective.Type is "Camp" or "Ruins" ? 8 : 2),
            BorderBrush = color, Background = Brushes.Black, BorderThickness = new Thickness(1),
            Child = label, Tag = position,
            ToolTip = $"{objective.Name} ({objective.Type})\n{ownership}"
        };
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
        if (_competitiveState is { HasLiveOwnership: true, HomeTeamId: > 0 } match && match.MapId == _metadata?.Id)
            mapName = $"{WvwApiClient.TeamName(match.HomeTeamId)} {mapName}";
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
