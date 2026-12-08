using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GW2Citadel.Core;
using GW2Citadel.Statistics;

namespace GW2Citadel;

public sealed class PersonalCombatPanel : StackPanel
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TextBlock _fight = Label();
    private readonly TextBlock _totals = Label();
    private readonly TextBlock _reading = Label();
    private readonly Button _toggle = new() { Content = "Start reading" };
    private readonly Button _choose = new() { Content = "Choose chat area" };
    private readonly VisibleCombatChatParser _parser = new();
    private PersonalCombatTotals _session = new();
    private CombatChatRegion? _region;
    private CancellationTokenSource? _reader;
    private long _generation;
    private TimeSpan _nextDisplay;
    private TimeSpan? _fightStarted;
    private MumbleLocationKey? _location;
    private TimeSpan? _lastFight;
    private bool _closed;
    public event Action<CombatChatRegion>? RegionSelected;

    public PersonalCombatPanel()
    {
        Margin = new Thickness(8);
        Children.Add(_fight);
        Children.Add(_totals);
        Children.Add(_reading);
        var buttons = new WrapPanel();
        var reset = new Button { Content = "Reset totals" };
        foreach (var button in new[] { _toggle, _choose, reset })
        {
            button.Padding = new Thickness(6, 2, 6, 2);
            button.Margin = new Thickness(0, 4, 6, 0);
            buttons.Children.Add(button);
        }
        Children.Add(buttons);
        _choose.Click += async (_, _) => await ChooseAsync();
        _toggle.Click += async (_, _) =>
        {
            if (_reader != null) StopReading("Reading stopped.");
            else if (_region == null) await ChooseAsync();
            else StartReading();
        };
        reset.Click += (_, _) => ResetTotals();
        _reading.Text = "Choose the message area of your English combat chat to count damage and self-healing.";
        SetConnection(default);
        ShowTotals();
    }

    private static TextBlock Label() => new() { Foreground = Brushes.WhiteSmoke,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };

    public void RestoreRegion(CombatChatRegion? region)
    {
        if (region is { IsValid: true }) _region = region;
    }

    private async Task ChooseAsync()
    {
        if (Window.GetWindow(this) is not { } owner) return;
        StopReading("Reading stopped.");
        _choose.IsEnabled = _toggle.IsEnabled = false;
        try
        {
            var region = await CombatChatRegionPicker.PickAsync(owner);
            if (_closed || region is null) return;
            _region = region;
            try { RegionSelected?.Invoke(region.Value); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(owner, "This area will work for this session. Citadel could not save it for next time.",
                    "Chat area", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            StartReading();
        }
        finally { _choose.IsEnabled = _toggle.IsEnabled = true; }
    }

    private void StartReading()
    {
        if (_closed || _reader != null || _region is not { } region) return;
        _reader = new CancellationTokenSource();
        _toggle.Content = "Stop reading";
        _reading.Text = "Focus Guild Wars 2 with the combat tab visible.";
        _ = ReadLoopAsync(region, _reader, ++_generation);
    }

    private async Task ReadLoopAsync(CombatChatRegion region, CancellationTokenSource reader, long generation)
    {
        var token = reader.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var lines = await CombatChatReader.ReadAsync(region, token);
                    if (generation != _generation) return;
                    var hits = _parser.Observe(lines);
                    _session.Observe(hits, _clock.Elapsed);
                    _reading.Text = "Reading visible English combat lines. Totals update every 30 seconds.";
                    if (_clock.Elapsed >= _nextDisplay)
                    {
                        ShowTotals();
                        _nextDisplay = _clock.Elapsed + TimeSpan.FromSeconds(30);
                    }
                }
                catch (InvalidOperationException error)
                {
                    if (generation != _generation) return;
                    _parser.Reset();
                    _session.Pause();
                    _reading.Text = error.Message;
                }
                await Task.Delay(900, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (generation == _generation) StopReading("Reading stopped. " + error.Message);
        }
        finally { reader.Dispose(); }
    }

    public void SetConnection(MumbleState state)
    {
        if (_location != state.LocationKey || !state.IsConnected)
        {
            _fightStarted = _lastFight = null;
            _location = state.LocationKey;
        }
        bool active = state.IsConnected && (state.UiState & 64) != 0;
        if (active) _fightStarted ??= _clock.Elapsed;
        else if (_fightStarted is { } start)
        {
            _lastFight = _clock.Elapsed - start;
            _fightStarted = null;
        }
        var duration = _fightStarted is { } started ? _clock.Elapsed - started : _lastFight;
        _fight.Text = !state.IsConnected ? "Fight timer waiting for Mumble Link"
            : (active ? "In combat" : "Out of combat") +
              (duration is { } d ? $"  ·  {Math.Floor(d.TotalMinutes):0}:{d.Seconds:00}" : "");
    }

    private void ShowTotals()
    {
        string dps = _session.DamagePerSecond?.ToString("N1") ?? "—";
        _totals.Text = $"Dealt {_session.DamageDealt:N0}  ·  Taken {_session.DamageTaken:N0}  ·  Hits dealt {_session.OutgoingHitCount:N0}\n" +
            $"Observed DPS {dps}  ·  {_session.ReadingTime.TotalSeconds:N0}s of chat observed  ·  Crits {_session.CriticalHitCount:N0}";
        _totals.Text += $"  ·  Self-healing {_session.SelfHealing:N0}";
        if (_session.LargestHit is { } largest)
            _totals.Text += $"\nBiggest hit {largest.Amount:N0}  ·  {largest.Skill} on {largest.Target}";
    }

    public void ResetTotals()
    {
        _session = new PersonalCombatTotals();
        _parser.Reset();
        _nextDisplay = TimeSpan.Zero;
        ShowTotals();
    }

    private void StopReading(string status)
    {
        _generation++;
        _reader?.Cancel();
        _reader = null;
        _parser.Reset();
        _session.Pause();
        _toggle.Content = "Start reading";
        _reading.Text = status;
        ShowTotals();
    }

    public void Shutdown()
    {
        _closed = true;
        StopReading("Reading stopped.");
    }
}
