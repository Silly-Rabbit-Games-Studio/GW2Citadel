using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GW2Citadel;

public sealed class ModuleWindow : Window
{
	private readonly TextBlock _body;

	public string Body
	{
		get
		{
			return _body.Text;
		}
		set
		{
			_body.Text = value;
		}
	}

	public ModuleWindow(string title, string body, double left, double top)
	{
		base.Title = "GW2Citadel " + title;
		base.Width = 300.0;
		base.Height = 155.0;
		base.Left = left;
		base.Top = top;
		base.Topmost = true;
		base.ShowInTaskbar = false;
		base.WindowStyle = WindowStyle.None;
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		TextBlock element = new TextBlock
		{
			Text = title,
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			FontWeight = FontWeights.Bold,
			FontSize = 13.0
		};
		_body = new TextBlock
		{
			Text = body,
			Foreground = new SolidColorBrush(Color.FromRgb(232, 237, 243)),
			Margin = new Thickness(0.0, 12.0, 0.0, 0.0),
			TextWrapping = TextWrapping.Wrap
		};
		StackPanel child = new StackPanel
		{
			Children = 
			{
				(UIElement)element,
				(UIElement)_body
			}
		};
		base.Content = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(225, 22, 28, 37)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(90, 109, 122, 138)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(13.0),
			Child = child
		};
		base.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			if (e.LeftButton == MouseButtonState.Pressed)
			{
				DragMove();
			}
		};
	}
}
