using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Core;

namespace GW2Citadel;

public sealed class ApiWindow : Window
{
	private readonly Gw2ApiClient _api = new Gw2ApiClient();

	private readonly PasswordBox _key = new PasswordBox();

	private readonly TextBlock _status = new TextBlock
	{
		TextWrapping = TextWrapping.Wrap,
		Foreground = Brushes.White
	};

	public ApiWindow()
	{
		base.Title = "GW2Citadel API";
		base.Width = 520.0;
		base.Height = 520.0;
		base.Topmost = true;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		Button button = new Button
		{
			Content = "SAVE & CONNECT",
			Margin = new Thickness(0.0, 8.0, 8.0, 8.0),
			Padding = new Thickness(10.0, 6.0, 10.0, 6.0)
		};
		button.Click += async delegate
		{
			await ConnectAsync();
		};
		Button button2 = new Button
		{
			Content = "CLEAR KEY",
			Margin = new Thickness(0.0, 8.0, 0.0, 8.0),
			Padding = new Thickness(10.0, 6.0, 10.0, 6.0)
		};
		button2.Click += delegate
		{
			CredentialStore.Clear();
			_key.Clear();
			_status.Text = "Saved API key removed.";
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal
		};
		stackPanel.Children.Add(button);
		stackPanel.Children.Add(button2);
		StackPanel stackPanel2 = new StackPanel
		{
			Margin = new Thickness(18.0)
		};
		stackPanel2.Children.Add(new TextBlock
		{
			Text = "GUILD WARS 2 API",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontSize = 18.0,
			FontWeight = FontWeights.Bold
		});
		stackPanel2.Children.Add(new TextBlock
		{
			Text = "Public game data works without a key. Private character, build, and equipment information requires an ArenaNet API key with account, characters, and builds permissions.",
			TextWrapping = TextWrapping.Wrap,
			Foreground = new SolidColorBrush(Color.FromRgb(190, 200, 212)),
			Margin = new Thickness(0.0, 8.0, 0.0, 12.0)
		});
		stackPanel2.Children.Add(new TextBlock
		{
			Text = "API key (stored in Windows Credential Manager):",
			Foreground = Brushes.White
		});
		stackPanel2.Children.Add(_key);
		stackPanel2.Children.Add(stackPanel);
		stackPanel2.Children.Add(new ScrollViewer
		{
			Content = _status,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Height = 330.0
		});
		base.Content = stackPanel2;
		base.Loaded += async delegate
		{
			_key.Password = CredentialStore.Load() ?? "";
			await LoadPublicAsync();
			if (_key.Password.Length > 0)
			{
				await ConnectAsync();
			}
		};
		base.Closed += delegate
		{
			_api.Dispose();
		};
	}

	private async Task LoadPublicAsync()
	{
		try
		{
			TextBlock status = _status;
			status.Text = await _api.LoadPublicDataAsync();
		}
		catch (Exception ex)
		{
			_status.Text = "Public API unavailable: " + ex.Message;
		}
	}

	private async Task ConnectAsync()
	{
		if (string.IsNullOrWhiteSpace(_key.Password))
		{
			_status.Text = "Enter an ArenaNet API key first.";
			return;
		}
		try
		{
			CredentialStore.Save(_key.Password.Trim());
			_status.Text = "Connecting securely to ArenaNet...";
			TextBlock status = _status;
			status.Text = await _api.LoadAccountSummaryAsync(_key.Password);
		}
		catch (Exception ex)
		{
			_status.Text = "API connection failed: " + ex.Message;
		}
	}
}
