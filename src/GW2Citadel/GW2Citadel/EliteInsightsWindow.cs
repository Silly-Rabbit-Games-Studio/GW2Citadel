using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GW2Citadel;

public sealed class EliteInsightsWindow : Window
{
	private const string ReleaseUrl = "https://github.com/baaron4/GW2-Elite-Insights-Parser/releases/tag/v3.26.0.0";

	private readonly string _logs;

	private readonly string _parser;

	private readonly TextBlock _status;

	public EliteInsightsWindow()
	{
		_logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Guild Wars 2", "addons", "arcdps", "arcdps.cbtlogs");
		_parser = Path.Combine(AppContext.BaseDirectory, "Elite Insights", "GuildWars2EliteInsights.exe");
		_status = new TextBlock
		{
			Foreground = Brushes.White,
			TextWrapping = TextWrapping.Wrap
		};
		base.Title = "GW2Citadel Elite Insights";
		base.Width = 470.0;
		base.Height = 285.0;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(18.0)
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "ELITE INSIGHTS REPORTS",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 17.0
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = "Turn arcDPS EVTC encounter logs into detailed HTML combat reports.",
			Foreground = new SolidColorBrush(Color.FromRgb(190, 200, 212)),
			Margin = new Thickness(0.0, 8.0, 0.0, 12.0),
			TextWrapping = TextWrapping.Wrap
		});
		stackPanel.Children.Add(MakeButton("PARSE LATEST LOG", delegate
		{
			ParseLatest();
		}));
		stackPanel.Children.Add(MakeButton("OPEN COMBAT LOG FOLDER", delegate
		{
			OpenLogs();
		}));
		stackPanel.Children.Add(MakeButton("OPEN OFFICIAL ELITE INSIGHTS DOWNLOAD", delegate
		{
			OpenOfficialDownload();
		}));
		_status.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		stackPanel.Children.Add(_status);
		base.Content = stackPanel;
		base.Loaded += delegate
		{
			_status.Text = (File.Exists(_parser) ? "Elite Insights is ready inside the GW2Citadel folder." : "Install Elite Insights into the 'Elite Insights' folder beside GW2Citadel.exe.");
		};
	}

	private void ParseLatest()
	{
		if (!File.Exists(_parser))
		{
			_status.Text = "Elite Insights is not installed. Download it from the official project and extract it into the Elite Insights folder.";
			return;
		}
		string? text = FindLatestLog();
		if (text == null)
		{
			_status.Text = "No arcDPS EVTC logs were found yet.";
			return;
		}
		Process.Start(new ProcessStartInfo(_parser, "\"" + text + "\"")
		{
			WorkingDirectory = Path.GetDirectoryName(_parser)
		});
		_status.Text = "Opened the latest encounter: " + Path.GetFileName(text);
	}

	private string? FindLatestLog()
	{
		if (!Directory.Exists(_logs))
		{
			return null;
		}
		return (from path in Directory.EnumerateFiles(_logs, "*", SearchOption.AllDirectories)
			where path.EndsWith(".evtc", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".zevtc", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".evtc.zip", StringComparison.OrdinalIgnoreCase)
			select path).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
	}

	private void OpenLogs()
	{
		Directory.CreateDirectory(_logs);
		Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _logs + "\"")
		{
			UseShellExecute = true
		});
	}

	private void OpenOfficialDownload()
	{
		try
		{
			Process.Start(new ProcessStartInfo("https://github.com/baaron4/GW2-Elite-Insights-Parser/releases/tag/v3.26.0.0")
			{
				UseShellExecute = true
			});
			_status.Text = "Opened the official Elite Insights release. GW2Citadel did not download or install anything.";
		}
		catch (Exception ex)
		{
			_status.Text = "Could not open the official release: " + ex.Message;
		}
	}

	private static Button MakeButton(string text, RoutedEventHandler handler)
	{
		Button button = new Button();
		button.Content = text;
		button.Padding = new Thickness(10.0, 6.0, 10.0, 6.0);
		button.Margin = new Thickness(0.0, 3.0, 0.0, 3.0);
		button.HorizontalAlignment = HorizontalAlignment.Left;
		button.Click += handler;
		return button;
	}
}
