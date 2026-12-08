using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GW2Citadel.Core;

namespace GW2Citadel;

public sealed class CombatChatRegionPicker : Window
{
    private readonly Button _pick = new() { Padding = new Thickness(8, 4, 8, 4) };
    private readonly Button _use = new() { Content = "Use this area", IsEnabled = false, Padding = new Thickness(8, 4, 8, 4) };
    private readonly TextBlock _message = new() { Margin = new Thickness(0, 12, 0, 12), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Corner? _first;
    private CombatChatRegion? _selection;
    private int _seconds;

    private CombatChatRegionPicker(Window owner)
    {
        Title = "Choose the combat chat area";
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = "Open an English combat-only chat tab in Guild Wars 2. Choose each corner of the message text, leaving out tabs, the typing box and other chat. Move this dialog aside if it covers the chat.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(_message);
        var buttons = new WrapPanel();
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(8, 4, 8, 4) };
        _use.Margin = new Thickness(6, 0, 6, 0);
        buttons.Children.Add(_pick);
        buttons.Children.Add(_use);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        Reset("After clicking a corner button, focus the game and hold your pointer at that corner for five seconds.");
        _pick.Click += (_, _) => StartCountdown();
        _use.Click += (_, _) => DialogResult = true;
        _timer.Tick += (_, _) => Tick();
        Closed += (_, _) => _timer.Stop();
    }

    public static async Task<CombatChatRegion?> PickAsync(Window owner)
    {
        // Let the opening menu close before showing a modal window.
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (!owner.IsLoaded) return null;
        var picker = new CombatChatRegionPicker(owner);
        return picker.ShowDialog() == true ? picker._selection : null;
    }

    private void StartCountdown()
    {
        if (_selection.HasValue) Reset("");
        _pick.IsEnabled = false;
        _seconds = 5;
        ShowCountdown();
        _timer.Start();
    }

    private void ShowCountdown() =>
        _message.Text = $"Focus Guild Wars 2 and hold the pointer at the {(_first.HasValue ? "bottom-right" : "top-left")} corner. Sampling in {_seconds}…";

    private void Tick()
    {
        if (--_seconds > 0)
        {
            ShowCountdown();
            return;
        }
        _timer.Stop();
        _pick.IsEnabled = true;
        Corner? current = ReadCorner();
        if (current is not { } point)
        {
            _message.Text = "No corner recorded. Focus Guild Wars 2 and keep your pointer inside its game window, then try again.";
            return;
        }
        if (_first is not { } first)
        {
            _first = point;
            _pick.Content = "Choose bottom-right";
            _message.Text = $"Top-left saved at ({point.X}, {point.Y}). Return here to choose the bottom-right corner.";
            return;
        }
        if (point.Window != first.Window || point.Width != first.Width || point.Height != first.Height)
        {
            Reset("The game window or its size changed. Choose both corners again.");
            return;
        }
        var region = new CombatChatRegion(first.X, first.Y, point.X - first.X + 1, point.Y - first.Y + 1);
        if (!region.IsValid)
        {
            _message.Text = "Choose a bottom-right corner below and to the right of the first, around the chat text only.";
            return;
        }
        _selection = region;
        _use.IsEnabled = true;
        _pick.Content = "Choose again";
        _message.Text = $"Selected {region.Width} × {region.Height} pixels at ({first.X}, {first.Y}). Click Use this area to start.";
    }

    private void Reset(string message)
    {
        _message.Text = message;
        _first = null;
        _selection = null;
        _use.IsEnabled = false;
        _pick.Content = "Choose top-left";
    }

    private readonly record struct Corner(nint Window, int Width, int Height, int X, int Y);

    private static Corner? ReadCorner()
    {
        nint previous = SetThreadDpiAwarenessContext(new nint(-4)); // Per-monitor aware v2
        try
        {
            if (!CombatChatReader.TryGetForegroundGameWindow(out nint window) ||
                !NativeMethods.GetClientRect(window, out var bounds) ||
                !GetCursorPos(out var position) ||
                !ScreenToClient(window, ref position) ||
                NativeMethods.GetForegroundWindow() != window ||
                position.X < bounds.Left || position.X >= bounds.Right ||
                position.Y < bounds.Top || position.Y >= bounds.Bottom)
                return null;
            return new Corner(window, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, position.X, position.Y);
        }
        finally
        {
            if (previous != 0) SetThreadDpiAwarenessContext(previous);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint value);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativeMethods.NativePoint point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(nint window, ref NativeMethods.NativePoint point);
}
