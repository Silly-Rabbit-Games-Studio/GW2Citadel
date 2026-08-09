using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Map;
using GW2Citadel.MarkerMirror;

namespace GW2Citadel;

public sealed class MapControlsWindow : Window
{
    private MapControlSettings _settings;
    private readonly Action<MapControlSettings> _changed;
    private readonly Func<Task> _saveDiagnostic;
    private readonly TextBlock _reminderLabel;

    public MapControlsWindow(
        MapControlSettings settings,
        Action<MapControlSettings> changed,
        Func<Task> saveDiagnostic)
    {
        _settings = settings;
        _changed = changed;
        _saveDiagnostic = saveDiagnostic;
        Title = "GW2Citadel Map Events & Layers";
        Width = 360;
        Height = 650;
        MinWidth = 300;
        MinHeight = 450;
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

        content.Children.Add(Heading("VISIBLE GW2 MARKERS"));
        content.Children.Add(Check(
            "VISIBLE GW2 MARKERS",
            settings.VisibleMarkers.Enabled,
            value => Update(_settings with
            {
                VisibleMarkers = _settings.VisibleMarkers with { Enabled = value }
            })));
        content.Children.Add(Check(
            "COMMANDER TAGS",
            settings.VisibleMarkers.Commanders,
            value => Update(_settings with
            {
                VisibleMarkers = _settings.VisibleMarkers with { Commanders = value }
            })));
        content.Children.Add(Check(
            "PARTY / SQUAD MEMBERS",
            settings.VisibleMarkers.PartyAndSquad,
            value => Update(_settings with
            {
                VisibleMarkers = _settings.VisibleMarkers with { PartyAndSquad = value }
            })));
        content.Children.Add(Check(
            "MENTOR TAGS",
            settings.VisibleMarkers.Mentors,
            value => Update(_settings with
            {
                VisibleMarkers = _settings.VisibleMarkers with { Mentors = value }
            })));
        content.Children.Add(Check(
            "SQUAD MAP MARKERS",
            settings.VisibleMarkers.SquadMarkers,
            value => Update(_settings with
            {
                VisibleMarkers = _settings.VisibleMarkers with { SquadMarkers = value }
            })));
        content.Children.Add(Note("Capture rate"));
        var captureRate = new ComboBox { Margin = new Thickness(0, 3, 0, 8) };
        foreach (MarkerCaptureRate rate in Enum.GetValues<MarkerCaptureRate>())
        {
            captureRate.Items.Add(new ComboBoxItem
            {
                Content = CaptureRateLabel(rate),
                Tag = rate,
                IsSelected = rate == settings.VisibleMarkers.Rate
            });
        }
        captureRate.SelectionChanged += (_, _) =>
        {
            if (captureRate.SelectedItem is ComboBoxItem { Tag: MarkerCaptureRate rate })
            {
                Update(_settings with
                {
                    VisibleMarkers = _settings.VisibleMarkers with { Rate = rate }
                });
            }
        };
        content.Children.Add(captureRate);
        content.Children.Add(Note(
            "Third-party tools are used at the account owner's risk. ArenaNet does not approve or endorse GW2Citadel."));
        content.Children.Add(Note(
            "Normal marker mirroring processes cropped minimap pixels in memory and never writes frames."));
        var diagnostic = new Button
        {
            Content = "SAVE ONE CROPPED MINIMAP FRAME...",
            Padding = new Thickness(9, 5, 9, 5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 5, 0, 4)
        };
        diagnostic.Click += async (_, _) =>
        {
            diagnostic.IsEnabled = false;
            try
            {
                await _saveDiagnostic();
            }
            catch (Exception exception)
            {
                diagnostic.ToolTip = $"Diagnostic did not complete: {exception.Message}";
            }
            finally
            {
                diagnostic.IsEnabled = true;
            }
        };
        content.Children.Add(diagnostic);
        content.Children.Add(Note(
            "This diagnostic requires a separate confirmation and saves only one approved minimap crop."));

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

    private static string CaptureRateLabel(MarkerCaptureRate rate) => rate switch
    {
        MarkerCaptureRate.Low => "LOW (2 FPS)",
        MarkerCaptureRate.Smooth => "SMOOTH (10 FPS)",
        _ => "BALANCED (5 FPS)"
    };
}
