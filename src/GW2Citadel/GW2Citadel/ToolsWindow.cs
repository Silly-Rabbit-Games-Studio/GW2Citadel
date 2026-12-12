using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GW2Citadel;

public sealed class ToolsWindow : Window
{
	public ToolsWindow()
	{
		base.Title = "GW2Citadel Tools";
		base.Width = 330.0;
		base.Height = 510.0;
		base.Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(18.0)
		};
		stackPanel.Children.Add(new TextBlock
		{
			Text = "GW2CITADEL TOOLS",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 17.0,
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0)
		});
		stackPanel.Children.Add(MakeButton("GUILD WARS 2 API", delegate
		{
			ApiWindow apiWindow = new ApiWindow();
			apiWindow.Owner = this;
			apiWindow.Topmost = base.Topmost;
			apiWindow.Show();
		}));
		stackPanel.Children.Add(MakeButton("GW2EFFICIENCY", delegate
		{
			EfficiencyWindow efficiencyWindow = new EfficiencyWindow();
			efficiencyWindow.Owner = this;
			efficiencyWindow.Topmost = base.Topmost;
			efficiencyWindow.Show();
		}));
		stackPanel.Children.Add(MakeButton("ELITE INSIGHTS REPORTS", delegate
		{
			EliteInsightsWindow eliteInsightsWindow = new EliteInsightsWindow();
			eliteInsightsWindow.Owner = this;
			eliteInsightsWindow.Topmost = base.Topmost;
			eliteInsightsWindow.Show();
		}));
		stackPanel.Children.Add(new TextBlock
		{
			Text = "HELP & GUIDES",
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			Margin = new Thickness(0.0, 14.0, 0.0, 5.0)
		});
		stackPanel.Children.Add(MakeButton("HARDSTUCK", delegate
		{
			OpenResource("Hardstuck", "https://hardstuck.gg/");
		}));
		stackPanel.Children.Add(MakeButton("GW2 MISTS", delegate
		{
			OpenResource("GW2 Mists", "https://gw2mists.com/en");
		}));
		stackPanel.Children.Add(MakeButton("GUILDJEN BUILDS", delegate
		{
			OpenResource("GuildJen Builds", "https://guildjen.com/gw2-builds/");
		}));
		stackPanel.Children.Add(MakeButton("SNOW CROWS", delegate
		{
			OpenResource("Snow Crows", "https://snowcrows.com/");
		}));
		stackPanel.Children.Add(MakeButton("GUILD WARS 2 WIKI", delegate
		{
			OpenResource("Guild Wars 2 Wiki", "https://wiki.guildwars2.com/wiki/Main_Page");
		}));
		base.Content = stackPanel;
	}

	private void OpenResource(string title, string url)
	{
		WebResourceWindow.ShowResource(this, title, url, base.Topmost);
	}

	private static Button MakeButton(string label, Action action)
	{
		Button button = new Button();
		button.Content = label;
		button.Padding = new Thickness(12.0, 9.0, 12.0, 9.0);
		button.Margin = new Thickness(0.0, 4.0, 0.0, 4.0);
		button.HorizontalContentAlignment = HorizontalAlignment.Left;
		button.Click += delegate
		{
			action();
		};
		return button;
	}
}
