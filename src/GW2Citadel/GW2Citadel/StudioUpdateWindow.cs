using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Updates;

namespace GW2Citadel;

internal sealed class StudioUpdateWindow : Window
{
    private readonly StudioUpdateService? _service;
    private readonly Action<string> _restart;
    private readonly TextBlock _status;
    private readonly Button _check;
    private readonly Button _apply;
    private bool _busy;
    private bool _closed;

    public StudioUpdateWindow(StudioUpdateService? service, Action<string> restart)
    {
        _service = service;
        _restart = restart;
        Title = "GW2Citadel app updates";
        Width = 390;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));
        Foreground = Brushes.White;

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(new TextBlock
        {
            Text = $"Installed version  {OverlayWindow.InstalledVersion}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 15
        });
        if (_service != null)
        {
            content.Children.Add(new TextBlock
            {
                Text = $"Citadel checks every {StudioUpdateService.CheckInterval.TotalMinutes:0} minutes while open.",
                Foreground = new SolidColorBrush(Color.FromRgb(204, 214, 226)),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 14) };
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        content.Children.Add(_status);
        var actions = new WrapPanel();
        _check = new Button { Content = "Check now", Padding = new Thickness(10, 4, 10, 4) };
        _apply = new Button
        {
            Content = "Restart to update",
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(8, 0, 0, 0)
        };
        _check.Click += CheckNow;
        _apply.Click += Restart;
        actions.Children.Add(_check);
        actions.Children.Add(_apply);
        content.Children.Add(actions);
        Content = content;
        if (_service != null)
            _service.Changed += ServiceChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            if (_service != null)
                _service.Changed -= ServiceChanged;
        };
        Refresh();
    }

    private void ServiceChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(new Action(Refresh));
    }

    private void Refresh()
    {
        if (_closed) return;
        _status.Text = _service?.Status ?? "App updates are unavailable in this session.";
        _check.IsEnabled = _service != null && !_busy;
        _apply.Visibility = _service?.ReadyVersion != null ? Visibility.Visible : Visibility.Collapsed;
        _apply.IsEnabled = !_busy;
    }

    private async void CheckNow(object sender, RoutedEventArgs e)
    {
        if (_service == null || _busy) return;
        _busy = true;
        Refresh();
        try { await _service.CheckNowAsync(); }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private async void Restart(object sender, RoutedEventArgs e)
    {
        if (_service == null || _busy) return;
        _busy = true;
        Refresh();
        try
        {
            string? executable = await _service.PrepareRestartAsync();
            if (!_closed && executable != null)
                _restart(executable);
        }
        catch (Exception error)
        {
            if (!_closed)
                MessageBox.Show(this, error.Message, "Could not restart GW2Citadel",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }
}
