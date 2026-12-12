using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using GW2Citadel.Core;

namespace GW2Citadel;

public sealed class CombatChatRegionPicker : Window
{
    private const string DragHint = "Drag around the full width of several combat messages. Esc cancels.";
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Color.FromArgb(14, 0, 0, 0)) };
    private readonly Rectangle _outline = new() { Stroke = Brushes.Gold, StrokeThickness = 2,
        Fill = new SolidColorBrush(Color.FromArgb(28, 255, 195, 44)), IsHitTestVisible = false,
        Visibility = Visibility.Hidden };
    private readonly TextBlock _hint = new() { Foreground = Brushes.WhiteSmoke, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, MaxWidth = 370 };
    private readonly Button _use = new() { Content = "Use this area", IsEnabled = false, Padding = new Thickness(8, 4, 8, 4) };
    private nint _game;
    private uint _gameProcessId;
    private nint _window;
    private ClientArea _bounds;
    private Pixel? _anchor;
    private CombatChatRegion? _selection;

    private CombatChatRegionPicker(Window owner)
    {
        Title = "Choose the combat chat area";
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 410;
        Height = 145;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = true;

        var waiting = new StackPanel();
        waiting.Children.Add(new TextBlock { Text = "Focus Guild Wars 2 to choose your chat area",
            FontWeight = FontWeights.SemiBold, FontSize = 16, Foreground = Brushes.White });
        waiting.Children.Add(new TextBlock { Margin = new Thickness(0, 6, 0, 8), TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.WhiteSmoke, Text = "Open your English combat chat, then switch back to the game. A transparent selection tool will appear over the game window." });
        waiting.Children.Add(CancelButton());
        Content = PanelBorder(waiting, new Thickness(14));

        Loaded += (_, _) => { _window = new WindowInteropHelper(this).Handle; _timer.Start(); };
        _timer.Tick += (_, _) => CheckGame();
        Closed += (_, _) => _timer.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
            else if (e.Key == Key.Enter && _use.IsEnabled) { e.Handled = true; Confirm(); }
        };
    }

    public static async Task<CombatChatRegion?> PickAsync(Window owner)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (!owner.IsLoaded) return null;
        var picker = new CombatChatRegionPicker(owner);
        return picker.ShowDialog() == true ? picker._selection : null;
    }

    private static Border PanelBorder(UIElement content, Thickness padding) => new()
    {
        Child = content, Padding = padding, Background = new SolidColorBrush(Color.FromRgb(28, 32, 39)),
        BorderThickness = new Thickness(1), BorderBrush = Brushes.DarkGoldenrod
    };

    private Button CancelButton()
    {
        var button = new Button { Content = "Cancel", Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => DialogResult = false;
        return button;
    }

    private void CheckGame()
    {
        if (_game != 0)
        {
            if (!StillSelectingGame() || (ReadBounds(_window) != _bounds && !PositionOverlay()))
                DialogResult = false;
            return;
        }
        if (!CombatChatReader.TryGetForegroundGameWindow(out var game)) return;
        ClientArea? bounds = ReadBounds(game);
        if (bounds == null || NativeMethods.GetWindowThreadProcessId(game, out _gameProcessId) == 0 ||
            NativeMethods.GetForegroundWindow() != game) return;
        _game = game;
        _bounds = bounds.Value;
        ShowOverlay();
    }

    private bool StillSelectingGame()
    {
        nint focus = NativeMethods.GetForegroundWindow();
        return (focus == _window || focus == _game) && IsWindowVisible(_game) && !NativeMethods.IsIconic(_game) &&
            NativeMethods.GetWindowThreadProcessId(_game, out uint processId) != 0 &&
            processId == _gameProcessId && ReadBounds(_game) == _bounds;
    }

    private void ShowOverlay()
    {
        _hint.Text = DragHint;
        var controls = new WrapPanel();
        controls.Children.Add(_hint);
        _use.Margin = new Thickness(8, 0, 8, 0);
        _use.Click += (_, _) => Confirm();
        controls.Children.Add(_use);
        controls.Children.Add(CancelButton());
        var toolbar = PanelBorder(controls, new Thickness(8));
        toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.VerticalAlignment = VerticalAlignment.Top;

        _canvas.Cursor = Cursors.Cross;
        _canvas.Children.Add(_outline);
        var overlay = new Grid();
        overlay.Children.Add(_canvas);
        overlay.Children.Add(toolbar);
        Content = overlay;
        _canvas.MouseLeftButtonDown += (_, e) =>
        {
            if (!StillSelectingGame() || ReadPixel() is not { } start || !_canvas.CaptureMouse()) return;
            _anchor = start;
            _selection = null;
            _use.IsEnabled = false;
            Draw(start);
            e.Handled = true;
        };
        _canvas.MouseMove += (_, _) =>
        {
            if (_anchor.HasValue && ReadPixel() is { } cursor) Draw(cursor);
        };
        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!_anchor.HasValue) return;
            if (!StillSelectingGame() || ReadPixel() is not { } end) { DialogResult = false; return; }
            Draw(end);
            _anchor = null;
            _canvas.ReleaseMouseCapture();
            _use.IsEnabled = _selection is { IsValid: true };
            _hint.Text = _use.IsEnabled ? _hint.Text + "  Drag again to change."
                : "Choose just the message area, between 32 × 12 and 3072 × 1536 pixels.";
            e.Handled = true;
        };
        _canvas.LostMouseCapture += (_, _) =>
        {
            if (_anchor == null) return;
            _anchor = null;
            _selection = null;
            _outline.Visibility = Visibility.Hidden;
            _use.IsEnabled = false;
            _hint.Text = DragHint;
        };

        // Set native physical bounds to cover just the game client on its own monitor.
        Topmost = true;
        if (!PositionOverlay())
        {
            DialogResult = false;
            return;
        }
        Activate();
    }

    private bool PositionOverlay()
    {
        using var dpi = new PhysicalCoordinates();
        const uint noActivate = 0x0010;
        return SetWindowPos(_window, new nint(-1), _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, noActivate);
    }

    private void Draw(Pixel end)
    {
        if (_anchor is not { } start) return;
        var region = new CombatChatRegion(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            Math.Abs(start.X - end.X) + 1, Math.Abs(start.Y - end.Y) + 1);
        _selection = region;
        var xScale = _canvas.ActualWidth / _bounds.Width;
        var yScale = _canvas.ActualHeight / _bounds.Height;
        Canvas.SetLeft(_outline, region.X * xScale);
        Canvas.SetTop(_outline, region.Y * yScale);
        _outline.Width = region.Width * xScale;
        _outline.Height = region.Height * yScale;
        _outline.Visibility = Visibility.Visible;
        _hint.Text = $"{region.Width} × {region.Height} pixels." +
            (region.Width < 320 || region.Height < 64 ? " Include several complete lines." : "");
    }

    private void Confirm()
    {
        DialogResult = _selection is { IsValid: true } && StillSelectingGame();
    }

    private Pixel? ReadPixel()
    {
        using var dpi = new PhysicalCoordinates();
        if (!GetCursorPos(out var p)) return null;
        return new Pixel(Math.Clamp(p.X - _bounds.X, 0, _bounds.Width - 1),
            Math.Clamp(p.Y - _bounds.Y, 0, _bounds.Height - 1));
    }

    private static ClientArea? ReadBounds(nint window)
    {
        using var dpi = new PhysicalCoordinates();
        var origin = new NativeMethods.NativePoint();
        if (!NativeMethods.GetClientRect(window, out var rect) || !NativeMethods.ClientToScreen(window, ref origin)
            || rect.Right <= 0 || rect.Bottom <= 0) return null;
        return new ClientArea(origin.X, origin.Y, rect.Right, rect.Bottom);
    }

    private readonly record struct Pixel(int X, int Y);
    private readonly record struct ClientArea(int X, int Y, int Width, int Height);

    private readonly struct PhysicalCoordinates : IDisposable
    {
        private readonly nint _previous;
        public PhysicalCoordinates() => _previous = SetThreadDpiAwarenessContext(new nint(-4));
        public void Dispose() { if (_previous != 0) SetThreadDpiAwarenessContext(_previous); }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint value);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativeMethods.NativePoint point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
