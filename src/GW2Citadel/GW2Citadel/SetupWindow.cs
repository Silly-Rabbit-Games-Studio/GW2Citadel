using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Core;

namespace GW2Citadel;

public sealed class SetupWindow : Window
{
	private sealed record Addon(string Name, string FileName, string OfficialUrl, bool Optional = false);

	private static readonly Addon[] Addons = new Addon[6]
	{
		new Addon("arcDPS", "d3d11.dll", "https://www.deltaconnected.com/arcdps/x64"),
		new Addon("arcDPS bridge", "arcdps_bridge.dll", "https://github.com/knobin/arcdps_bridge/releases"),
		new Addon("Unofficial Extras", "arcdps_unofficial_extras.dll", "https://github.com/Krappa322/arcdps_unofficial_extras_releases/releases"),
		new Addon("Healing Stats", "arcdps_healing_stats.dll", "https://github.com/Krappa322/arcdps_healing_stats/releases"),
		new Addon("Boon Table", "d3d9_arcdps_table.dll", "https://github.com/knoxfighter/GW2-ArcDPS-Boon-Table/releases"),
		new Addon("GW2-SCT scrolling combat text", "addons\\gw2-sct.dll", "https://github.com/jake-greygoose/GW2-SCT/releases", Optional: true)
	};

	private readonly TextBox _gameFolder = new TextBox
	{
		Margin = new Thickness(0.0, 5.0, 0.0, 8.0)
	};

	private readonly TextBlock _status = new TextBlock
	{
		Foreground = Brushes.White,
		TextWrapping = TextWrapping.Wrap
	};

	public SetupWindow()
	{
		base.Title = "GW2Citadel Add-on Check";
		base.Width = 650.0;
		base.Height = 590.0;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		_gameFolder.Text = DetectGameFolder();
		Button button = new Button
		{
			Content = "CHECK INSTALLED FILES",
			Padding = new Thickness(11.0, 6.0, 11.0, 6.0),
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0)
		};
		button.Click += delegate
		{
			CheckFiles();
		};
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(18.0)
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "SAFE ADD-ON CHECK",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 18.0
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = "GW2Citadel no longer bundles, downloads, or installs third-party game DLLs. Check what is installed here, then use the official project pages below.",
			Foreground = new SolidColorBrush(Color.FromRgb(190, 200, 212)),
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 8.0, 0.0, 10.0)
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = "Guild Wars 2 folder",
			Foreground = Brushes.White
		});
		stackPanel.Children.Add(_gameFolder);
		stackPanel.Children.Add(button);
		stackPanel.Children.Add(_status);
		stackPanel.Children.Add(new TextBlock
		{
			Text = "OFFICIAL DOWNLOAD SOURCES",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 14.0, 0.0, 6.0)
		});
		Addon[] addons = Addons;
		foreach (Addon addon in addons)
		{
			Button button2 = new Button
			{
				Content = "OPEN " + addon.Name.ToUpperInvariant(),
				HorizontalAlignment = HorizontalAlignment.Left,
				Padding = new Thickness(9.0, 5.0, 9.0, 5.0),
				Margin = new Thickness(0.0, 2.0, 0.0, 2.0),
				ToolTip = addon.OfficialUrl
			};
			button2.Click += delegate
			{
				OpenOfficialPage(addon);
			};
			stackPanel.Children.Add(button2);
		}
		base.Content = new ScrollViewer
		{
			Content = stackPanel,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		base.Loaded += delegate
		{
			CheckFiles();
		};
	}

	private void CheckFiles()
	{
		string folder = _gameFolder.Text.Trim().Trim('"');
		if (!File.Exists(Path.Combine(folder, "Gw2-64.exe")))
		{
			_status.Text = "Guild Wars 2 was not found in that folder.";
			return;
		}
		List<string> list = Addons.Select((Addon addon) => (File.Exists(Path.Combine(folder, addon.FileName)) ? "Installed" : "Missing") + " - " + addon.Name + (addon.Optional ? " (optional)" : string.Empty)).ToList();
		list.Add("");
		list.Add(GameDetector.IsRunning() ? "Guild Wars 2 is running. Close it before manually changing add-on files." : "File check complete. GW2Citadel did not change anything.");
		_status.Text = string.Join(Environment.NewLine, list);
	}

	private void OpenOfficialPage(Addon addon)
	{
		try
		{
			Process.Start(new ProcessStartInfo(addon.OfficialUrl)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			_status.Text = "Could not open " + addon.Name + ": " + ex.Message;
		}
	}

	private static string DetectGameFolder()
	{
		return new string[3] { "G:\\Guild wars 2", "C:\\Program Files\\Guild Wars 2", "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Guild Wars 2" }.FirstOrDefault((string path) => File.Exists(Path.Combine(path, "Gw2-64.exe"))) ?? string.Empty;
	}
}
