using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace GW2Citadel;

public sealed class WebResourceWindow : Window
{
	private static WebResourceWindow? _shared;

	private Uri _home;

	private readonly WebView2 _browser = new WebView2();

	private readonly TextBlock _heading;

	public static void ShowResource(Window owner, string title, string url, bool topmost)
	{
		if (_shared == null)
		{
			_shared = new WebResourceWindow(title, url)
			{
				Owner = owner,
				Topmost = topmost
			};
			_shared.Show();
			return;
		}
		_shared.Topmost = topmost;
		_shared.Navigate(title, url);
		if (!_shared.IsVisible)
		{
			_shared.Show();
		}
		_shared.Activate();
	}

	public WebResourceWindow(string resourceTitle, string homeUrl)
	{
		_home = new Uri(homeUrl);
		base.Title = "GW2Citadel - " + resourceTitle;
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
		stackPanel.Children.Add(MakeButton("FORWARD", delegate
		{
			if (_browser.CanGoForward)
			{
				_browser.GoForward();
			}
		}));
		stackPanel.Children.Add(MakeButton("HOME", delegate
		{
			_browser.Source = _home;
		}));
		stackPanel.Children.Add(MakeButton("REFRESH", delegate
		{
			_browser.Reload();
		}));
		stackPanel.Children.Add(MakeButton("OPEN IN BROWSER", delegate
		{
			Process.Start(new ProcessStartInfo(_browser.Source?.AbsoluteUri ?? _home.AbsoluteUri)
			{
				UseShellExecute = true
			});
		}));
		_heading = new TextBlock
		{
			Text = resourceTitle.ToUpperInvariant(),
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
		};
		stackPanel.Children.Add(_heading);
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
				_browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
				_browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
				_browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
				_browser.Source = _home;
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "The in-app browser could not start.\n\n" + ex.Message, "GW2Citadel", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			}
		};
		base.Closed += delegate
		{
			_browser.Dispose();
			_shared = null;
		};
	}

	private void Navigate(string resourceTitle, string homeUrl)
	{
		_home = new Uri(homeUrl);
		base.Title = "GW2Citadel - " + resourceTitle;
		_heading.Text = resourceTitle.ToUpperInvariant();
		if (_browser.CoreWebView2 != null)
		{
			_browser.Source = _home;
		}
	}

	private static Button MakeButton(string label, RoutedEventHandler handler)
	{
		Button button = new Button();
		button.Content = label;
		button.Padding = new Thickness(10.0, 5.0, 10.0, 5.0);
		button.Margin = new Thickness(4.0);
		button.Click += handler;
		return button;
	}
}
