using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GW2Citadel.Core;

namespace GW2Citadel;

public sealed class MapOverlayWindow : Window
{
	private sealed record MapInfo([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("type")] string Type, [property: JsonPropertyName("region_name")] string RegionName, [property: JsonPropertyName("min_level")] int MinLevel, [property: JsonPropertyName("max_level")] int MaxLevel);

	private readonly HttpClient _api = new HttpClient
	{
		BaseAddress = new Uri("https://api.guildwars2.com/")
	};

	private readonly TextBlock _mapName;

	private readonly TextBlock _details;

	private readonly TextBlock _tick;

	private readonly Button _interactiveMap;

	private int _loadedMapId = -1;

	private string _mapSummary = "";

	private string _mapUrl = "https://thatshaman.com/tools/worldmap/";

	public MapOverlayWindow(double left, double top)
	{
		base.Title = "GW2Citadel Map";
		base.Width = 340.0;
		base.Height = 205.0;
		base.Left = left;
		base.Top = top;
		base.Topmost = true;
		base.ShowInTaskbar = false;
		base.WindowStyle = WindowStyle.None;
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		_mapName = new TextBlock
		{
			Text = "NAVIGATION + MAP",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 14.0
		};
		_details = new TextBlock
		{
			Text = "Waiting for Mumble Link...",
			Foreground = new SolidColorBrush(Color.FromRgb(232, 237, 243)),
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 10.0, 0.0, 10.0)
		};
		_interactiveMap = new Button
		{
			Content = "OPEN TYRIA MAP",
			Padding = new Thickness(8.0, 4.0, 8.0, 4.0),
			HorizontalAlignment = HorizontalAlignment.Left
		};
		_interactiveMap.Click += delegate
		{
			Process.Start(new ProcessStartInfo(_mapUrl)
			{
				UseShellExecute = true
			});
		};
		_tick = new TextBlock
		{
			Text = "Mumble tick: waiting",
			Foreground = new SolidColorBrush(Color.FromRgb(160, 174, 190)),
			Margin = new Thickness(0.0, 7.0, 0.0, 0.0),
			FontSize = 11.0
		};
		StackPanel child = new StackPanel
		{
			Children = 
			{
				(UIElement)_mapName,
				(UIElement)_details,
				(UIElement)_interactiveMap,
				(UIElement)_tick
			}
		};
		base.Content = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(218, 22, 28, 37)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(120, 230, 185, 92)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(13.0),
			Child = child
		};
		base.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			if (e.LeftButton == MouseButtonState.Pressed && !(e.OriginalSource is Button))
			{
				try
				{
					DragMove();
				}
				catch
				{
				}
			}
		};
		base.Closed += delegate
		{
			_api.Dispose();
		};
	}

	public void UpdatePosition(MumbleState state, bool gameRunning)
	{
		if (!state.IsConnected)
		{
			_details.Text = (gameRunning ? "Guild Wars 2 detected. Mumble Link is unavailable." : "Waiting for Guild Wars 2 and Mumble Link...");
			_tick.Text = "Mumble tick: waiting";
			return;
		}
		_details.Text = $"Map ID {state.MapId}\nPosition: {state.X:0.0}, {state.Y:0.0}, {state.Z:0.0}{_mapSummary}";
		_tick.Text = $"Mumble tick: {state.UiTick}";
		if (state.MapId > 0 && state.MapId != _loadedMapId)
		{
			_loadedMapId = state.MapId;
			_mapSummary = "";
			LoadMapAsync(state.MapId);
		}
	}

	private async Task LoadMapAsync(int mapId)
	{
		try
		{
			MapInfo mapInfo = await _api.GetFromJsonAsync<MapInfo>($"v2/maps/{mapId}");
			if ((object)mapInfo != null && mapId == _loadedMapId)
			{
				_mapName.Text = mapInfo.Name.ToUpperInvariant();
				_mapSummary = $"\n{mapInfo.RegionName} • Level {mapInfo.MinLevel}-{mapInfo.MaxLevel}";
				bool flag;
				switch (mapInfo.Type)
				{
				case "Center":
				case "RedHome":
				case "BlueHome":
				case "GreenHome":
				case "EdgeOfTheMists":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				bool flag2 = flag;
				_mapUrl = (flag2 ? "https://wiki.guildwars2.com/wiki/World_versus_World#Maps" : "https://thatshaman.com/tools/worldmap/");
				_interactiveMap.Content = (flag2 ? "OPEN WVW MAP" : "OPEN TYRIA MAP");
			}
		}
		catch
		{
			if (mapId == _loadedMapId)
			{
				_mapName.Text = $"MAP {mapId}";
			}
		}
	}
}
