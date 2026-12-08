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
    private readonly TextBlock _areaInfo = Label();
    private readonly Button _toggle = new() { Content = "Start reading", IsEnabled = false };
    private readonly Button _choose = new() { Content = "Choose chat area" };
    private readonly VisibleCombatChatParser _parser = new();
    private PersonalCombatTotals _session = new();
    private CombatChatRegion? _region;
    private CancellationTokenSource? _reader;
    private long _generation;
    private TimeSpan _nextDisplay;
    private bool _showNextEntry = true;
    private long _entryCount;
    private string? _lastSkill;
    private string? _frameStatus;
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
        foreach (var button in new[] { _choose, _toggle, reset })
        {
            button.Padding = new Thickness(6, 2, 6, 2);
            button.Margin = new Thickness(0, 4, 6, 0);
            buttons.Children.Add(button);
        }
        Children.Add(buttons);
        _areaInfo.Visibility = Visibility.Collapsed;
        Children.Add(_areaInfo);
        _choose.Click += async (_, _) => await ChooseAsync();
        _toggle.Click += (_, _) =>
        {
            if (_reader != null) StopReading();
            else StartReading();
        };
        reset.Click += (_, _) => ResetTotals();
        _reading.Text = StoppedStatus();
        SetConnection(default);
        ShowTotals();
    }

    private static TextBlock Label() => new() { Foreground = Brushes.WhiteSmoke,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };

    public void RestoreRegion(CombatChatRegion? region)
    {
        if (region is not { IsValid: true } area) return;
        SetRegion(area);
        _reading.Text = StoppedStatus();
    }

    private void SetRegion(CombatChatRegion area)
    {
        _region = area;
        _toggle.IsEnabled = true;
        _areaInfo.Text = $"Chat area {area.Width} × {area.Height} pixels.";
        if (area.Width < 320 || area.Height < 64)
            _areaInfo.Text += " Small selection. For best results, include the full width of the chat text and several complete message lines.";
        _areaInfo.Visibility = Visibility.Visible;
    }

    private string StoppedStatus() => _region.HasValue
        ? "Reading is off. Select Start reading to use your saved chat area."
        : "Select Choose chat area to start reading your English combat messages.";

    private async Task ChooseAsync()
    {
        if (Window.GetWindow(this) is not { } owner) return;
        StopReading();
        _choose.IsEnabled = _toggle.IsEnabled = false;
        try
        {
            var region = await CombatChatRegionPicker.PickAsync(owner);
            if (_closed || region is null) return;
            SetRegion(region.Value);
            try { RegionSelected?.Invoke(region.Value); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(owner, "This area will work for this session. Citadel could not save it for next time.",
                    "Chat area", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            StartReading();
        }
        finally
        {
            _choose.IsEnabled = true;
            _toggle.IsEnabled = _region.HasValue;
        }
    }

    private void StartReading()
    {
        if (_closed || _reader != null || _region is not { } region) return;
        _reader = new CancellationTokenSource();
        _toggle.Content = "Stop reading";
        _reading.Text = "Reading is on. Focus Guild Wars 2 with the combat tab visible to establish the starting point.";
        _ = ReadLoopAsync(region, _reader, ++_generation);
    }

    private async Task ReadLoopAsync(CombatChatRegion region, CancellationTokenSource reader, long generation)
    {
        var token = reader.Token;
        try
        {
            using var capture = new CombatChatReader();
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var lines = await capture.ReadFrameAsync(region, token);
                    if (generation != _generation) return;
                    ObserveFrame(lines);
                }
                catch (InvalidOperationException error)
                {
                    if (generation != _generation) return;
                    PauseForCapture(error.Message);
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

    private void ObserveFrame(string[] lines)
    {
        var hits = _parser.Observe(lines);
        var now = _clock.Elapsed;
        _session.Observe(hits, now);
        var frame = _parser.LastFrame;
        if (hits.Count > 0)
        {
            _entryCount += hits.Count;
            _lastSkill = hits[^1].Skill;
            _frameStatus = hits.Count == 1 ? "Counted 1 new combat entry." : $"Counted {hits.Count} new combat entries.";
        }
        else if (frame.ReadableLines == 0)
            _frameStatus = "No readable text in the selected area. Keep combat chat visible and check the selection.";
        else if (frame.RecognizedLines == 0)
            _frameStatus = $"Text lines read: {frame.ReadableLines}. No supported combat messages. Check your English damage and healing filters.";
        else if (frame.IsBaseline)
            _frameStatus = "Starting point recorded. Make a new hit or self-heal to count it.";
        else
            _frameStatus = "Combat messages are readable. Waiting for a new hit or self-heal.";
        _reading.Text = _frameStatus;

        if (now >= _nextDisplay || (_showNextEntry && hits.Count > 0))
        {
            if (hits.Count > 0) _showNextEntry = false;
            ShowTotals();
            _nextDisplay = now + TimeSpan.FromSeconds(30);
        }
    }

    private void PauseForCapture(string reason)
    {
        string status = $"Reading paused. {reason}";
        if (_frameStatus != null) status += $"\nLast check — {_frameStatus}";
        if (_reading.Text == status) return;
        _parser.Reset();
        _session.Pause();
        _showNextEntry = true;
        ShowTotals();
        _reading.Text = status;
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
        if (_lastSkill != null)
            _totals.Text += $"\nCounted entries {_entryCount:N0}  ·  Last skill {_lastSkill}";
        if (_session.LargestHit is { } largest)
            _totals.Text += $"\nBiggest hit {largest.Amount:N0}  ·  {largest.Skill} on {largest.Target}";
    }

    public void ResetTotals()
    {
        _session = new PersonalCombatTotals();
        _parser.Reset();
        _entryCount = 0;
        _lastSkill = _frameStatus = null;
        _showNextEntry = true;
        _nextDisplay = TimeSpan.Zero;
        _reading.Text = _reader == null ? StoppedStatus() : "Totals cleared. Return to the game and wait for the next chat reading.";
        ShowTotals();
    }

    private void StopReading(string? status = null)
    {
        _generation++;
        _reader?.Cancel();
        _reader = null;
        _parser.Reset();
        _session.Pause();
        _frameStatus = null;
        _showNextEntry = true;
        _toggle.Content = "Start reading";
        _reading.Text = status ?? StoppedStatus();
        ShowTotals();
    }

    public void Shutdown()
    {
        _closed = true;
        StopReading("Reading stopped.");
    }
}
