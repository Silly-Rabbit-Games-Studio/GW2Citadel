using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Map;

namespace GW2Citadel;

public sealed class MapControlsWindow : Window
{
    private MapControlSettings _settings;
    private readonly Action<MapControlSettings> _changed;
    private readonly TextBlock _reminderLabel;

    public MapControlsWindow(MapControlSettings settings, Action<MapControlSettings> changed)
    {
        _settings = settings;
        _changed = changed;
        Title = "GW2Citadel Map Events & Layers";
        Width = 330;
        Height = 430;
        MinWidth = 300;
        MinHeight = 390;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(Heading("MAP EVENTS & LAYERS"));
        content.Children.Add(Note("Turn map information on or off. Scheduled events are estimates, not live instance state."));
        content.Children.Add(Check("EVENTS (SCHEDULED)", settings.EventsEnabled, value => Update(_settings with { EventsEnabled = value })));
        content.Children.Add(Check("DAILIES (API KEY)", settings.DailiesEnabled, value => Update(_settings with { DailiesEnabled = value })));
        content.Children.Add(Check("WAYPOINTS", settings.WaypointsEnabled, value => Update(_settings with { WaypointsEnabled = value })));
        content.Children.Add(Check("LANDMARKS", settings.LandmarksEnabled, value => Update(_settings with { LandmarksEnabled = value })));
        content.Children.Add(Check("VISTAS", settings.VistasEnabled, value => Update(_settings with { VistasEnabled = value })));
        content.Children.Add(Check("HERO POINTS", settings.HeroPointsEnabled, value => Update(_settings with { HeroPointsEnabled = value })));
        content.Children.Add(Check("WVW OBJECTIVES", settings.WvwObjectivesEnabled, value => Update(_settings with { WvwObjectivesEnabled = value })));
        content.Children.Add(Heading("EVENT REMINDER"));
        _reminderLabel = Note($"{settings.ReminderMinutes} minutes before scheduled start");
        content.Children.Add(_reminderLabel);
        var reminder = new Slider { Minimum = 5, Maximum = 30, Value = settings.ReminderMinutes, TickFrequency = 5, IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 10) };
        reminder.ValueChanged += (_, _) =>
        {
            int minutes = MapControlSettings.SnapReminderMinutes((int)Math.Round(reminder.Value));
            _reminderLabel.Text = $"{minutes} minutes before scheduled start";
            Update(_settings with { ReminderMinutes = minutes });
        };
        content.Children.Add(reminder);
        content.Children.Add(Note("Current-map event rows and verified markers appear only when EVENTS is enabled and a reviewed schedule entry exists."));
        var close = new Button { Content = "DONE", Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => Close();
        content.Children.Add(close);
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void Update(MapControlSettings settings)
    {
        _settings = settings;
        _changed(settings);
    }

    private CheckBox Check(string title, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = title, IsChecked = value, Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 6) };
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }

    private static TextBlock Heading(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)), FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 8, 0, 6) };
    private static TextBlock Note(string text) => new() { Text = text, Foreground = new SolidColorBrush(Color.FromRgb(205, 215, 227)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 6) };
}
