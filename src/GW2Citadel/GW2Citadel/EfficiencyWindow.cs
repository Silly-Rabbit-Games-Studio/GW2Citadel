using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace GW2Citadel;

public sealed class EfficiencyWindow : Window
{
	private static readonly Uri Home = new Uri("https://gw2efficiency.com/");

	private readonly WebView2 _browser = new WebView2();

	public EfficiencyWindow()
	{
		base.Title = "GW2Citadel - GW2Efficiency";
		base.Width = 1180.0;
		base.Height = 760.0;
		base.MinWidth = 760.0;
		base.MinHeight = 480.0;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Background = new SolidColorBrush(Color.FromRgb(22, 28, 37))
		};
		stackPanel.Children.Add(MakeButton("BACK", delegate
		{
			if (_browser.CanGoBack)
			{
				_browser.GoBack();
			}
		}));
		stackPanel.Children.Add(MakeButton("HOME", delegate
		{
			_browser.Source = Home;
		}));
		stackPanel.Children.Add(MakeButton("API KEYS", delegate
		{
			_browser.Source = new Uri("https://gw2efficiency.com/user/api-keys");
		}));
		stackPanel.Children.Add(MakeButton("OPEN IN BROWSER", delegate
		{
			Process.Start(new ProcessStartInfo(_browser.Source?.AbsoluteUri ?? Home.AbsoluteUri)
			{
				UseShellExecute = true
			});
		}));
		stackPanel.Children.Add(new TextBlock
		{
			Text = "GW2Efficiency inside GW2Citadel",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
		});
		DockPanel dockPanel = new DockPanel();
		DockPanel.SetDock(stackPanel, Dock.Top);
		dockPanel.Children.Add(stackPanel);
		dockPanel.Children.Add(_browser);
		base.Content = dockPanel;
		base.Loaded += async delegate
		{
			try
			{
				await _browser.EnsureCoreWebView2Async();
				_browser.Source = Home;
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "The Microsoft Edge WebView could not start.\n\n" + ex.Message, "GW2Citadel", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			}
		};
	}

	private static Button MakeButton(string label, RoutedEventHandler action)
	{
		Button button = new Button();
		button.Content = label;
		button.Padding = new Thickness(10.0, 5.0, 10.0, 5.0);
		button.Margin = new Thickness(4.0);
		button.Click += action;
		return button;
	}
}
