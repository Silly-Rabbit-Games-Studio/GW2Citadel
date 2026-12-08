using System;
using System.CodeDom.Compiler;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using GW2Citadel.Core;
using GW2Citadel.Map;
using GW2Citadel.Statistics;
using GW2Citadel.Updates;

namespace GW2Citadel;

public class OverlayWindow : Window, IComponentConnector
{
	private static readonly Brush ConnectedBrush = new SolidColorBrush(Color.FromRgb(92, 201, 132));

	private static readonly Brush GameOnlyBrush = new SolidColorBrush(Color.FromRgb(230, 185, 92));

	private static readonly Brush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(217, 90, 90));

	private readonly MumbleLinkReader _mumble = new MumbleLinkReader();

	private readonly OwnedStatisticsProvider _statisticsProvider;

	private readonly UpdateNotificationMonitor _updateNotifications;

	private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();

	private MapOverlayWindow _map;

	private StatisticsWindow _statistics;

	private UpdateStatusWindow _updateStatus = null!;

	private StudioUpdateService? _studioUpdates;
	private StudioUpdateWindow? _studioUpdateWindow;
	private TextBlock? _versionLabel;
	internal static readonly string InstalledVersion = typeof(App).Assembly
		.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

	private CitadelSettings _settings = new CitadelSettings();

	private bool _stayOnTop = true;

	internal Button TopmostButton;

	internal Ellipse LinkIndicator;

	private bool _contentLoaded;

	private Window[] Panels => new Window[3] { _map, _statistics, _updateStatus };

	public OverlayWindow(
		OwnedStatisticsProvider statisticsProvider,
		UpdateNotificationMonitor updateNotifications)
	{
		ArgumentNullException.ThrowIfNull(statisticsProvider);
		ArgumentNullException.ThrowIfNull(updateNotifications);
		_statisticsProvider = statisticsProvider;
		_updateNotifications = updateNotifications;
		InitializeComponent();
		base.Loaded += OnLoaded;
		base.Closing += OnClosing;
	}

	private async void OnLoaded(object sender, RoutedEventArgs e)
	{
		_studioUpdates = (Application.Current as App)?.StudioUpdates;
		if (_studioUpdates != null)
			_studioUpdates.Changed += StudioUpdateChanged;
		_versionLabel = FindVersionLabel(this);
		if (_versionLabel != null)
			_versionLabel.MouseLeftButtonDown += OpenReadyUpdate;
		RefreshVersionLabel();
		_settings = SettingsStore.LoadOrCreate();
		_map = new MapOverlayWindow(24.0, 100.0, _settings.VisibleMarkers, _settings.WvwFollowTeamId);
		_updateStatus = new UpdateStatusWindow(_updateNotifications);
		_updateStatus.AttachBelow(_map);
		_updateStatus.Show();
		_statistics = new StatisticsWindow(_statisticsProvider, 340.0, 100.0, _settings.ColumnDetail);
		_statistics.Personal.RestoreRegion(_settings.PersonalChatRegion);
		_statistics.Personal.RegionSelected += region =>
		{
			_settings = SettingsStore.LoadOrCreate() with { PersonalChatRegion = region };
			SettingsStore.Save(_settings);
		};
		_statistics.Select(StatisticsTab.Personal);
		_statistics.Show();
		try
		{
			string previousTooltip = null;
			Brush previousBrush = null;
			int? previousMapId = null;
			bool? previousCommander = null;
			while (!_shutdown.IsCancellationRequested)
			{
				bool flag = GameDetector.IsRunning();
				MumbleState state = _mumble.TryRead().RequireRunningGame(flag);
				Brush brush = (state.IsConnected ? ConnectedBrush : (flag ? GameOnlyBrush : DisconnectedBrush));
				string text = (state.IsConnected ? "Guild Wars 2 and Mumble Link connected" : (flag ? "Guild Wars 2 detected; Mumble Link unavailable" : "Guild Wars 2 not detected"));
				if (brush != previousBrush)
				{
					Ellipse linkIndicator = LinkIndicator;
					Brush fill;
					previousBrush = (fill = brush);
					linkIndicator.Fill = fill;
				}
				if (text != previousTooltip)
				{
					Ellipse linkIndicator2 = LinkIndicator;
					string toolTip;
					previousTooltip = (toolTip = text);
					linkIndicator2.ToolTip = toolTip;
				}
				_map.UpdatePosition(state, flag);
				_statistics.Personal.SetConnection(state);
				if (state.IsConnected &&
					(previousMapId != state.MapId || previousCommander != state.IsCommander))
				{
					_statisticsProvider.Apply(new NormalizedCombatEvent(
						NormalizedEventKind.Context,
						"MumbleLink",
						DateTimeOffset.UtcNow,
						state.UiTick,
						Status: $"Map {state.MapId}; Commander {(state.IsCommander ? "on" : "off")}"));
					previousMapId = state.MapId;
					previousCommander = state.IsCommander;
				}
				await Task.Delay(MinimapRefreshPolicy.PositionInterval, _shutdown.Token);
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	private static TextBlock? FindVersionLabel(DependencyObject node)
	{
		if (node is TextBlock text && text.Text.StartsWith("GW2 CITADEL v", StringComparison.OrdinalIgnoreCase))
			return text;
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
			if (FindVersionLabel(VisualTreeHelper.GetChild(node, i)) is TextBlock label)
				return label;
		return null;
	}

	private void StudioUpdateChanged()
	{
		if (!Dispatcher.HasShutdownStarted)
			Dispatcher.BeginInvoke(new Action(RefreshVersionLabel));
	}

	private void RefreshVersionLabel()
	{
		if (_versionLabel == null)
			return;
		string? ready = _studioUpdates?.ReadyVersion;
		_versionLabel.Text = ready == null ? $"GW2 CITADEL v{InstalledVersion}" : $"UPDATE v{ready}";
		_versionLabel.ToolTip = ready == null ? null : $"Open the update to v{ready}. Installed version: {InstalledVersion}.";
		_versionLabel.Cursor = ready == null ? null : Cursors.Hand;
	}

	private void OpenReadyUpdate(object sender, MouseButtonEventArgs e)
	{
		if (_studioUpdates?.ReadyVersion == null)
			return;
		e.Handled = true;
		OpenStudioUpdates();
	}

	private static void Toggle(Window panel)
	{
		if (panel.IsVisible)
		{
			panel.Hide();
		}
		else
		{
			panel.Show();
		}
	}

	private void ToggleNavigation(object sender, RoutedEventArgs e)
	{
		Toggle(_map);
	}

	private void OpenMainMenu(object sender, RoutedEventArgs e)
	{
		ContextMenu contextMenu = new ContextMenu
		{
			PlacementTarget = (sender as UIElement),
			Placement = PlacementMode.Bottom
		};
		contextMenu.Items.Add(MakeActionItem(_map.IsVisible ? "HIDE MAP" : "SHOW MAP", delegate
		{
			Toggle(_map);
		}));
		contextMenu.Items.Add(MakeActionItem("MAP EVENTS & LAYERS", _map.OpenControls));
		contextMenu.Items.Add(MakeActionItem("SWITCH LOCAL / ZONE / WORLD MAP", _map.ToggleMapView));
		contextMenu.Items.Add(new Separator());
		contextMenu.Items.Add(MakeStatisticsItem("COMBAT METER", StatisticsTab.Personal));
		contextMenu.Items.Add(MakeStatisticsItem("ARCDPS / EXTENSION", StatisticsTab.Combat));
		contextMenu.Items.Add(MakeStatisticsItem("HEALING", StatisticsTab.Healing));
		contextMenu.Items.Add(MakeStatisticsItem("BOONS", StatisticsTab.Boons));
		contextMenu.Items.Add(MakeStatisticsItem("NPCS", StatisticsTab.Npcs));
		contextMenu.Items.Add(MakeStatisticsItem("WVW SIEGE", StatisticsTab.Siege));
		contextMenu.Items.Add(MakeStatisticsItem("REAL TIME", StatisticsTab.RealTime));
		contextMenu.Items.Add(MakeColumnDetailSliderItem());
		contextMenu.Items.Add(new Separator());
		contextMenu.Items.Add(MakeActionItem("TOOLS AND GUIDES", delegate
		{
			OpenTools(sender, e);
		}));
		contextMenu.Items.Add(MakeActionItem("ADD-ON SETUP", delegate
		{
			OpenSetup(sender, e);
		}));
		contextMenu.Items.Add(MakeActionItem("APP UPDATES", OpenStudioUpdates));
		contextMenu.Items.Add(new Separator());
		contextMenu.Items.Add(MakeActionItem("RESET ENCOUNTER", _statistics.ResetEncounter));
		contextMenu.Items.Add(MakeActionItem("CLEAR REAL TIME FEED", _statistics.ClearRealTimeFeed));
		contextMenu.Items.Add(MakeAutoResetSliderItem());
		contextMenu.IsOpen = true;
	}

	private MenuItem MakeColumnDetailSliderItem()
	{
		var label = new TextBlock { Margin = new Thickness(4, 2, 4, 2) };
		var slider = new Slider
		{
			Minimum = 0,
			Maximum = 2,
			Value = (int)_statistics.ColumnDetail,
			TickFrequency = 1,
			IsSnapToTickEnabled = true,
			Width = 180,
			Margin = new Thickness(6, 2, 6, 6)
		};
		void ApplyLevel()
		{
			var level = (ColumnDetailLevel)(int)Math.Round(slider.Value);
			label.Text = $"COLUMN DETAIL: {level.ToString().ToUpperInvariant()}";
			_statistics.SetColumnDetail(level);
			_settings = SettingsStore.LoadOrCreate() with { ColumnDetail = level };
			SettingsStore.Save(_settings);
		}
		slider.ValueChanged += delegate { ApplyLevel(); };
		ApplyLevel();
		var panel = new StackPanel();
		panel.Children.Add(label);
		panel.Children.Add(slider);
		return new MenuItem { Header = panel, StaysOpenOnClick = true };
	}

	private MenuItem MakeAutoResetSliderItem()
	{
		var label = new TextBlock { Text = "AUTO RESET: 5 MINUTES", Margin = new Thickness(4, 2, 4, 2) };
		var slider = new Slider { Minimum = 1, Maximum = 30, Value = 5, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 180, Margin = new Thickness(6, 2, 6, 6) };
		slider.ValueChanged += delegate
		{
			int minutes = MapControlSettings.ClampResetMinutes((int)Math.Round(slider.Value));
			label.Text = $"AUTO RESET: {minutes} MINUTES";
			_statistics.SetEncounterTimeout(minutes);
		};
		var panel = new StackPanel();
		panel.Children.Add(label);
		panel.Children.Add(slider);
		return new MenuItem { Header = panel, StaysOpenOnClick = true };
	}

	private void OpenStatisticsMenu(object sender, RoutedEventArgs e)
	{
		new ContextMenu
		{
			PlacementTarget = (sender as UIElement),
			Placement = PlacementMode.Bottom,
			Items =
			{
			(object)MakeStatisticsItem("COMBAT METER", StatisticsTab.Personal),
				(object)MakeStatisticsItem("ARCDPS / EXTENSION", StatisticsTab.Combat),
				(object)MakeStatisticsItem("HEALING", StatisticsTab.Healing),
				(object)MakeStatisticsItem("BOONS", StatisticsTab.Boons),
				(object)MakeStatisticsItem("NPCS", StatisticsTab.Npcs),
				(object)MakeStatisticsItem("WVW SIEGE", StatisticsTab.Siege),
				(object)MakeStatisticsItem("REAL TIME", StatisticsTab.RealTime)
			},
			IsOpen = true
		};
	}

	private MenuItem MakeStatisticsItem(string title, StatisticsTab tab)
	{
		MenuItem menuItem = new MenuItem();
		menuItem.Header = title;
		menuItem.Click += delegate
		{
			_statistics.Select(tab);
			ShowStatistics();
		};
		return menuItem;
	}

	private static MenuItem MakeActionItem(string title, Action action)
	{
		MenuItem menuItem = new MenuItem();
		menuItem.Header = title;
		menuItem.Click += delegate
		{
			action();
		};
		return menuItem;
	}

	private void ToggleCombat(object sender, RoutedEventArgs e)
	{
		_statistics.Select(StatisticsTab.Personal);
		ShowStatistics();
	}

	private void ToggleHealing(object sender, RoutedEventArgs e)
	{
		_statistics.Select(StatisticsTab.Healing);
		ShowStatistics();
	}

	private void ToggleBoons(object sender, RoutedEventArgs e)
	{
		_statistics.Select(StatisticsTab.Boons);
		ShowStatistics();
	}

	private void OpenApi(object sender, RoutedEventArgs e)
	{
		ApiWindow apiWindow = new ApiWindow();
		apiWindow.Owner = this;
		apiWindow.Left = base.Left + 40.0;
		apiWindow.Top = base.Top + 55.0;
		apiWindow.Show();
	}

	private void OpenTools(object sender, RoutedEventArgs e)
	{
		ToolsWindow toolsWindow = new ToolsWindow();
		toolsWindow.Owner = this;
		toolsWindow.Left = base.Left + 100.0;
		toolsWindow.Top = base.Top + 55.0;
		toolsWindow.Topmost = _stayOnTop;
		toolsWindow.Show();
	}

	private void OpenSetup(object sender, RoutedEventArgs e)
	{
		SetupWindow setupWindow = new SetupWindow(_updateNotifications);
		setupWindow.Owner = this;
		setupWindow.Left = base.Left + 80.0;
		setupWindow.Top = base.Top + 55.0;
		setupWindow.Topmost = _stayOnTop;
		setupWindow.Show();
	}

	private void OpenStudioUpdates()
	{
		if (_studioUpdateWindow == null && Application.Current is App app)
		{
			_studioUpdateWindow = new StudioUpdateWindow(_studioUpdates, app.RestartIntoStudioUpdate)
			{
				Owner = this,
				Topmost = _stayOnTop,
				WindowStartupLocation = WindowStartupLocation.CenterOwner
			};
			_studioUpdateWindow.Closed += (_, _) => _studioUpdateWindow = null;
			_studioUpdateWindow.Show();
		}
		_studioUpdateWindow?.Activate();
	}

	private void OpenEfficiency(object sender, RoutedEventArgs e)
	{
		EfficiencyWindow efficiencyWindow = new EfficiencyWindow();
		efficiencyWindow.Owner = this;
		efficiencyWindow.Left = Math.Max(0.0, base.Left - 420.0);
		efficiencyWindow.Top = base.Top + 55.0;
		efficiencyWindow.Topmost = _stayOnTop;
		efficiencyWindow.Show();
	}

	private void OpenEliteInsights(object sender, RoutedEventArgs e)
	{
		EliteInsightsWindow eliteInsightsWindow = new EliteInsightsWindow();
		eliteInsightsWindow.Owner = this;
		eliteInsightsWindow.Left = base.Left + 80.0;
		eliteInsightsWindow.Top = base.Top + 65.0;
		eliteInsightsWindow.Topmost = _stayOnTop;
		eliteInsightsWindow.Show();
	}

	private void ToggleTopmost(object sender, RoutedEventArgs e)
	{
		_stayOnTop = !_stayOnTop;
		base.Topmost = _stayOnTop;
		Window[] panels = Panels;
		for (int i = 0; i < panels.Length; i++)
		{
			panels[i].Topmost = _stayOnTop;
		}
		if (_studioUpdateWindow != null)
			_studioUpdateWindow.Topmost = _stayOnTop;
		TopmostButton.Content = (_stayOnTop ? "TOP" : "SHOW");
		TopmostButton.ToolTip = (_stayOnTop ? "Place GW2Citadel behind Guild Wars 2." : "Bring GW2Citadel back on top of Guild Wars 2.");
	}

	private void ResetCombat(object sender, RoutedEventArgs e)
	{
		_statistics.ResetEncounter();
	}

	private void ShowStatistics()
	{
		if (!_statistics.IsVisible)
		{
			_statistics.Show();
		}
		_statistics.Activate();
	}

	private void CloseCitadel(object sender, RoutedEventArgs e)
	{
		Close();
	}

	private void DragToolbar(object sender, MouseButtonEventArgs e)
	{
		if (e.LeftButton != MouseButtonState.Pressed)
		{
			return;
		}
		object originalSource = e.OriginalSource;
		for (DependencyObject val = (DependencyObject)((originalSource is DependencyObject) ? originalSource : null); val != null; val = VisualTreeHelper.GetParent(val))
		{
			if ((val is ButtonBase || val is Slider) ? true : false)
			{
				return;
			}
		}
		DragMove();
	}

	private void OnClosing(object? sender, CancelEventArgs e)
	{
		_shutdown.Cancel();
		if (_studioUpdates != null)
			_studioUpdates.Changed -= StudioUpdateChanged;
		if (_map != null)
		{
			_map.StopVisibleMarkerMirror();
		}
		_mumble.Dispose();
		if (_map != null)
		{
			Window[] panels = Panels;
			for (int i = 0; i < panels.Length; i++)
			{
				panels[i].Close();
			}
		}
	}

	[DebuggerNonUserCode]
	[GeneratedCode("PresentationBuildTasks", "9.0.18.0")]
	public void InitializeComponent()
	{
		if (!_contentLoaded)
		{
			_contentLoaded = true;
			Uri resourceLocator = new Uri("/GW2Citadel;component/overlaywindow.xaml", UriKind.Relative);
			Application.LoadComponent(this, resourceLocator);
		}
	}

	[DebuggerNonUserCode]
	[GeneratedCode("PresentationBuildTasks", "9.0.18.0")]
	[EditorBrowsable(EditorBrowsableState.Never)]
	void IComponentConnector.Connect(int connectionId, object target)
	{
		switch (connectionId)
		{
		case 1:
			((Border)target).MouseLeftButtonDown += DragToolbar;
			break;
		case 2:
			((Button)target).Click += OpenMainMenu;
			break;
		case 3:
			TopmostButton = (Button)target;
			TopmostButton.Click += ToggleTopmost;
			break;
		case 4:
			LinkIndicator = (Ellipse)target;
			break;
		case 5:
			((Button)target).Click += CloseCitadel;
			break;
		default:
			_contentLoaded = true;
			break;
		}
	}
}
