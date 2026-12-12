using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GW2Citadel.Updates;

namespace GW2Citadel;

public sealed class UpdateStatusWindow : Window
{
    private readonly UpdateNotificationMonitor _monitor;
    private readonly TextBlock _persistentTitle;
    private readonly TextBlock _persistentMessage;
    private readonly StackPanel _planActionPanel;
    private readonly TextBlock _planActionTitle;
    private readonly TextBlock _planActionMessage;
    private readonly Border _toast;
    private readonly TextBlock _toastTitle;
    private readonly TextBlock _toastMessage;
    private readonly Button _action;
    private readonly Border _persistent;
    private readonly DispatcherTimer _refreshTimer;
    private DateTimeOffset? _compatibilityPendingSince;
    private UpdateNotification? _shown;
    private UpdateNotification? _toastShown;
    private bool _toastShowsResult;
    private Window? _anchor;
    private static readonly TimeSpan CompatibilityPendingAutoHide = TimeSpan.FromSeconds(18);
    private static readonly TimeSpan CombatReadyAutoHide = TimeSpan.FromSeconds(6);
    private DateTimeOffset? _combatReadySince;

    public static bool IsCombatReady(UpdateNotification notice) =>
        notice.Kind == UpdateNotificationKind.Verified &&
        string.Equals(notice.Title, UpdateNotification.CombatReadyTitle, StringComparison.Ordinal);

    public UpdateStatusWindow(UpdateNotificationMonitor monitor)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        Title = "GW2Citadel update status";
        Height = 118;
        MinWidth = 280;
        MaxWidth = 700;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;

        _persistentTitle = MakeText(FontWeights.Bold, 12, Brushes.White);
        _persistentMessage = MakeText(FontWeights.Normal, 11, new SolidColorBrush(Color.FromRgb(210, 218, 228)));
        AutomationProperties.SetLiveSetting(_persistentMessage, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_persistentMessage, "Persistent update status");

        _action = new Button
        {
            Content = UpdateNotification.OfficialArcDpsActionLabel,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 7, 0, 0),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(_action, UpdateNotification.OfficialArcDpsActionLabel);
        _action.Click += ConfirmOfficialArcDps;

        _planActionTitle = MakeText(FontWeights.Bold, 11, Brushes.White);
        _planActionMessage = MakeText(
            FontWeights.Normal,
            10,
            new SolidColorBrush(Color.FromRgb(210, 218, 228)));
        _planActionPanel = new StackPanel
        {
            Margin = new Thickness(0, 7, 0, 0),
            Visibility = Visibility.Collapsed
        };
        _planActionPanel.Children.Add(_planActionTitle);
        _planActionPanel.Children.Add(_planActionMessage);
        _planActionPanel.Children.Add(_action);

        var persistentContent = new StackPanel();
        persistentContent.Children.Add(_persistentTitle);
        persistentContent.Children.Add(_persistentMessage);
        persistentContent.Children.Add(_planActionPanel);
        _persistent = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 28, 37)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 7, 9, 7),
            Child = persistentContent
        };

        _toastTitle = MakeText(FontWeights.Bold, 11, Brushes.White);
        _toastMessage = MakeText(FontWeights.Normal, 10, new SolidColorBrush(Color.FromRgb(210, 218, 228)));
        var dismiss = new Button
        {
            Content = "Dismiss",
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetName(dismiss, "Dismiss update notification");
        var toastText = new StackPanel();
        toastText.Children.Add(_toastTitle);
        toastText.Children.Add(_toastMessage);
        var toastLayout = new Grid();
        toastLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toastLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toastLayout.Children.Add(toastText);
        Grid.SetColumn(dismiss, 1);
        toastLayout.Children.Add(dismiss);
        _toast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(248, 31, 41, 54)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(92, 201, 132)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 6, 9, 6),
            Margin = new Thickness(0, 5, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = toastLayout
        };
        dismiss.Click += (_, _) =>
        {
            if (_toastShowsResult)
                _monitor.AcknowledgeCurrentResult();
            _toast.Visibility = Visibility.Collapsed;
            _toastShowsResult = false;
            RefreshStatus();
        };
        AutomationProperties.SetLiveSetting(_toastMessage, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_toastMessage, "Update transition notification");

        var root = new StackPanel();
        root.Children.Add(_persistent);
        root.Children.Add(_toast);
        Content = root;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _refreshTimer.Tick += (_, _) => RefreshStatus();
        Loaded += (_, _) =>
        {
            RefreshStatus();
            _refreshTimer.Start();
        };
        Closed += (_, _) => _refreshTimer.Stop();
    }

    public void AttachBelow(Window anchor)
    {
        _anchor = anchor ?? throw new ArgumentNullException(nameof(anchor));
        _anchor.LocationChanged += (_, _) => PositionBelowAnchor();
        _anchor.SizeChanged += (_, _) => PositionBelowAnchor();
        _anchor.IsVisibleChanged += (_, _) => Visibility = _anchor.IsVisible ? Visibility.Visible : Visibility.Hidden;
        PositionBelowAnchor();
    }

    public void RefreshStatus()
    {
        UpdateNotification current = _monitor.Current;
        UpdateNotification? planAction = _monitor.CurrentPlanAction;
        UpdateNotification? result = _monitor.CurrentResult;
        UpdateNotification? transition = SelectTransition(_shown, current, result);
        bool suppressPersistent = ShouldSuppressCompatibilityPending(current);
        _persistent.Visibility = suppressPersistent ? Visibility.Collapsed : Visibility.Visible;
        _persistentTitle.Text = current.Title;
        _persistentMessage.Text = current.Message;
        UpdateNotification? actionable = planAction ?? (current.RequiresConfirmation ? current : null);
        _planActionPanel.Visibility = actionable is null ? Visibility.Collapsed : Visibility.Visible;
        _planActionTitle.Text = actionable?.Title ?? string.Empty;
        _planActionMessage.Text = actionable?.Message ?? string.Empty;
        _action.Content = actionable?.ActionLabel ?? UpdateNotification.OfficialArcDpsActionLabel;
        _action.Visibility = actionable?.RequiresConfirmation == true ? Visibility.Visible : Visibility.Collapsed;
        if (transition is not null &&
            (_toast.Visibility != Visibility.Visible ||
             !string.Equals(_toastShown?.Identity, transition.Identity, StringComparison.Ordinal)))
        {
            _toastTitle.Text = transition.Title;
            _toastMessage.Text = transition.Message;
            _toast.Visibility = Visibility.Visible;
            _toastShown = transition;
            _toastShowsResult = result is not null;
        }
        _shown = current;
        SizeToContent = SizeToContent.Height;
        PositionBelowAnchor();
    }

    private bool ShouldSuppressCompatibilityPending(UpdateNotification current)
    {
        // "All good" needs no action: show it briefly, then get out of the way.
        if (IsCombatReady(current) && _monitor.CurrentPlanAction is null && !_monitor.HasUnacknowledgedResult)
        {
            _compatibilityPendingSince = null;
            _combatReadySince ??= DateTimeOffset.UtcNow;
            return DateTimeOffset.UtcNow - _combatReadySince >= CombatReadyAutoHide;
        }
        _combatReadySince = null;

        if (current.Kind != UpdateNotificationKind.CompatibilityPending)
        {
            _compatibilityPendingSince = null;
            return false;
        }

        if (_monitor.HasUnacknowledgedResult)
        {
            _compatibilityPendingSince = null;
            return false;
        }

        _compatibilityPendingSince ??= DateTimeOffset.UtcNow;
        return DateTimeOffset.UtcNow - _compatibilityPendingSince >= CompatibilityPendingAutoHide;
    }

    public static bool ShouldShowTransition(
        UpdateNotification? previous,
        UpdateNotification current,
        bool hasUnacknowledgedResult = false) =>
        UpdateNotificationTransition.ShouldToast(previous, current, hasUnacknowledgedResult);

    public static UpdateNotification? SelectTransition(
        UpdateNotification? previousPersistent,
        UpdateNotification persistent,
        UpdateNotification? durableResult) =>
        durableResult ?? (UpdateNotificationTransition.ShouldToast(previousPersistent, persistent) ? persistent : null);

    private void ConfirmOfficialArcDps(object sender, RoutedEventArgs e)
    {
        try
        {
            _monitor.OfficialArcDpsConfirmation.Authorize();
            ApplyImmediate(UpdateNotification.ForWaitingForGameExit());
            Application.Current.Shutdown();
        }
        catch (Exception error) when (
            error is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
        {
            ApplyImmediate(UpdateNotification.ForActionRequired(
                "The verified arcDPS update could not be authorized: " + error.Message));
        }
    }

    private void ApplyImmediate(UpdateNotification notice)
    {
        _persistentTitle.Text = notice.Title;
        _persistentMessage.Text = notice.Message;
        _planActionPanel.Visibility = Visibility.Collapsed;
        _action.Visibility = Visibility.Collapsed;
        _toastTitle.Text = notice.Title;
        _toastMessage.Text = notice.Message;
        _toast.Visibility = Visibility.Visible;
        _shown = notice;
    }

    private void PositionBelowAnchor()
    {
        if (_anchor is null)
            return;
        double anchorHeight = _anchor.ActualHeight > 0 ? _anchor.ActualHeight : _anchor.Height;
        double anchorWidth = _anchor.ActualWidth > 0 ? _anchor.ActualWidth : _anchor.Width;
        Left = _anchor.Left;
        Top = _anchor.Top + anchorHeight + 6;
        Width = Math.Max(MinWidth, anchorWidth);
    }

    private static TextBlock MakeText(FontWeight weight, double size, Brush foreground) => new()
    {
        FontWeight = weight,
        FontSize = size,
        Foreground = foreground,
        TextWrapping = TextWrapping.Wrap
    };
}
