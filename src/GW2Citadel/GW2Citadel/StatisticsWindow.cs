using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GW2Citadel.Statistics;

namespace GW2Citadel;

public sealed class StatisticsWindow : Window
{
    private readonly EncounterState _encounter = new();
    private readonly RealTimeFeed _feed = new();
    private readonly CombatEventNormalizer _compatibilityNormalizer = new();
    private readonly TabControl _tabs = new();
    private readonly Dictionary<StatisticsTab, DataGrid> _grids = new();
    private readonly TextBlock _status;
    private readonly DispatcherTimer _encounterTimer;
    private readonly DispatcherTimer _refreshTimer;
    private TimeSpan _encounterTimeout = TimeSpan.FromMinutes(5);
    private bool _dirty;

    public ColumnDetailLevel ColumnDetail { get; private set; }
    public bool DetailedColumns => ColumnDetail == ColumnDetailLevel.Detailed;

    public ObservableCollection<CombatRow> Combat { get; } = new();
    public ObservableCollection<HealingRow> Healing { get; } = new();
    public ObservableCollection<BoonRow> Boons { get; } = new();
    public ObservableCollection<NpcRow> Npcs { get; } = new();
    public ObservableCollection<NpcRow> Siege { get; } = new();
    public ObservableCollection<RealTimeRow> RealTime { get; } = new();

    public StatisticsWindow(
        double left,
        double top,
        ColumnDetailLevel columnDetail = ColumnDetailLevel.Essential)
    {
        Title = "GW2Citadel Statistics";
        Width = 540;
        Height = 285;
        MinWidth = 420;
        MinHeight = 180;
        Left = left;
        Top = top;
        Topmost = true;
        ShowInTaskbar = true;
        WindowStyle = WindowStyle.ToolWindow;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Background = new SolidColorBrush(Color.FromRgb(22, 28, 37));

        _tabs.Background = Brushes.Transparent;
        _tabs.BorderThickness = new Thickness(0);
        _tabs.Items.Add(MakeTab(StatisticsTab.Combat, "COMBAT", Combat,
            ("Player", "Player"), ("Profession", "Profession"), ("Target", "Target"),
            ("Damage", "Damage"), ("DPS", "Dps")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Healing, "HEALING", Healing,
            ("Player", "Player"), ("Target", "Target"), ("Profession", "Profession"),
            ("Healing skill/effect", "Skill"), ("Healing", "Healing"),
            ("HPS", "Hps"), ("Revives", "Revives")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Boons, "BOONS", Boons,
            ("Player", "Player"), ("Profession", "Profession"),
            ("Quick %", "Quickness"), ("Alac %", "Alacrity"), ("Might", "Might"),
            ("Prot %", "Protection"), ("Fury %", "Fury"), ("Regen %", "Regeneration"),
            ("Resol %", "Resolution"), ("Vigor %", "Vigor"), ("Stab", "Stability"),
            ("Aegis %", "Aegis"), ("Swift %", "Swiftness"), ("Resist %", "Resistance")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Npcs, "NPCS", Npcs,
            ("NPC", "Npc"), ("Target/Owner", "Target"), ("Type", "Type"),
            ("Damage taken", "DamageTaken")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Siege, "SIEGE", Siege,
            ("WvW weapon", "Npc"), ("Target/Owner", "Target"), ("Type", "Type"),
            ("Damage taken", "DamageTaken")));
        _tabs.Items.Add(MakeTab(StatisticsTab.RealTime, "REAL TIME", RealTime,
            ("Time", "Time"), ("Source", "Source"), ("Category", "Category"),
            ("Actor", "Actor"), ("Target", "Target"), ("Summary", "Summary"),
            ("Status", "Status")));

        _status = new TextBlock
        {
            Text = "Waiting for the GW2Citadel ArcDPS bridge.",
            Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 202)),
            FontSize = 11,
            Margin = new Thickness(6, 8, 6, 0)
        };
        var panel = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        panel.Children.Add(_status);
        panel.Children.Add(_tabs);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(245, 22, 28, 37)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(110, 230, 185, 92)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = panel
        };

        SetColumnDetail(columnDetail);
        _encounterTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _encounterTimer.Tick += (_, _) =>
        {
            if (_encounter.ShouldReset(DateTimeOffset.UtcNow, _encounterTimeout))
                ResetEncounter();
        };
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (!_dirty) return;
            _dirty = false;
            RefreshRows();
        };
        _encounterTimer.Start();
        _refreshTimer.Start();
        Closed += (_, _) =>
        {
            _encounterTimer.Stop();
            _refreshTimer.Stop();
        };
    }

    public void Apply(NormalizedCombatEvent record)
    {
        _encounter.Apply(record);
        _feed.Append(record);
        _dirty = true;
    }

    public void ApplyBridgeEvent(JsonElement message)
    {
        foreach (NormalizedCombatEvent record in
                 _compatibilityNormalizer.NormalizeArc(message, DateTimeOffset.UtcNow))
            Apply(record);
    }

    public void ApplyHealingProviderEvent(JsonElement message)
    {
        foreach (NormalizedCombatEvent record in
                 _compatibilityNormalizer.NormalizeHealing(message, DateTimeOffset.UtcNow))
            Apply(record);
    }

    public void Select(StatisticsTab tab) => _tabs.SelectedIndex = (int)tab;

    public void SetColumnDetail(ColumnDetailLevel level)
    {
        ColumnDetail = Enum.IsDefined(level) ? level : ColumnDetailLevel.Essential;
        foreach ((StatisticsTab tab, DataGrid grid) in _grids)
        foreach (DataGridColumn column in grid.Columns)
            column.Visibility = ColumnVisibilityPolicy.IsVisible(tab, column.SortMemberPath, ColumnDetail)
                ? Visibility.Visible
                : Visibility.Collapsed;
        Width = Math.Min(SystemParameters.WorkArea.Width, ColumnVisibilityPolicy.PreferredWidth(ColumnDetail));
        _status.Text = $"Column detail: {ColumnDetail.ToString().ToUpperInvariant()}";
    }

    public void SetDetailedColumns(bool show) =>
        SetColumnDetail(show ? ColumnDetailLevel.Detailed : ColumnDetailLevel.Essential);

    public void SetEncounterTimeout(int minutes)
    {
        _encounterTimeout = TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 30));
        _status.Text = $"Automatic encounter reset: {(int)_encounterTimeout.TotalMinutes} minutes without combat.";
    }

    public void SetBridgeStatus(bool connected, string message)
    {
        Apply(new NormalizedCombatEvent(
            NormalizedEventKind.Connection, "ArcDPS", DateTimeOffset.UtcNow, 0,
            Status: connected ? "connected" : "disconnected"));
        _status.Text = message;
        _status.Foreground = new SolidColorBrush(connected
            ? Color.FromRgb(92, 201, 132)
            : Color.FromRgb(230, 185, 92));
    }

    public void SetHealingProviderStatus(bool connected, string message)
    {
        Apply(new NormalizedCombatEvent(
            NormalizedEventKind.Connection, "HealingStats", DateTimeOffset.UtcNow, 0,
            Status: connected ? "connected" : "disconnected"));
        if (connected) _status.Text = message;
    }

    public void ResetEncounter()
    {
        _encounter.Reset(DateTimeOffset.UtcNow);
        _feed.Append(new NormalizedCombatEvent(
            NormalizedEventKind.Reset, "GW2Citadel", DateTimeOffset.UtcNow, 0,
            Status: "Encounter reset"));
        _status.Text = $"Encounter cleared after {(int)_encounterTimeout.TotalMinutes} minutes without combat.";
        _dirty = true;
        RefreshRows();
    }

    public void ClearRealTimeFeed()
    {
        _feed.Clear();
        _dirty = true;
        RefreshRows();
        _status.Text = "Real Time feed cleared.";
    }

    private void RefreshRows()
    {
        EncounterSnapshot snapshot = _encounter.CreateSnapshot();
        Replace(Combat, StatisticsProjection.Combat(snapshot));
        Replace(Healing, StatisticsProjection.Healing(snapshot));
        Replace(Boons, StatisticsProjection.Boons(snapshot));
        Replace(Npcs, StatisticsProjection.Npcs(snapshot));
        Replace(Siege, StatisticsProjection.Siege(snapshot));
        Replace(RealTime, _feed.Snapshot().Select(x => new RealTimeRow(
            x.Time.ToLocalTime().ToString("HH:mm:ss"), x.Source, x.Category,
            x.Actor, x.Target, x.Summary, x.Status)).ToArray());
    }

    private TabItem MakeTab<T>(
        StatisticsTab tab,
        string title,
        ObservableCollection<T> rows,
        params (string Header, string Property)[] columns)
    {
        var grid = new DataGrid
        {
            ItemsSource = rows,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            Background = new SolidColorBrush(Color.FromRgb(22, 28, 37)),
            Foreground = new SolidColorBrush(Color.FromRgb(232, 237, 243)),
            RowBackground = new SolidColorBrush(Color.FromRgb(22, 28, 37)),
            AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(27, 36, 48)),
            ColumnHeaderStyle = MakeColumnHeaderStyle(),
            GridLinesVisibility = DataGridGridLinesVisibility.None,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        foreach ((string header, string property) in columns)
        {
            var binding = new Binding(property);
            if (property is "Damage" or "DamageTaken" or "Healing") binding.StringFormat = "N0";
            else if (property is "Dps" or "Hps" or "Quickness" or "Alacrity" or "Might" or
                     "Protection" or "Fury" or "Regeneration" or "Resolution" or "Vigor" or
                     "Stability" or "Aegis" or "Swiftness" or "Resistance") binding.StringFormat = "N1";
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = binding,
                SortMemberPath = property
            });
        }
        _grids[tab] = grid;
        return new TabItem
        {
            Header = title,
            Content = grid,
            Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
            Background = new SolidColorBrush(Color.FromRgb(38, 47, 59))
        };
    }

    private static Style MakeColumnHeaderStyle()
    {
        var style = new Style(typeof(DataGridColumnHeader));
        style.Setters.Add(new Setter(
            Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(
                StatisticsGridPalette.HeaderRed,
                StatisticsGridPalette.HeaderGreen,
                StatisticsGridPalette.HeaderBlue))));
        style.Setters.Add(new Setter(
            Control.ForegroundProperty,
            new SolidColorBrush(Color.FromRgb(
                StatisticsGridPalette.HeaderTextRed,
                StatisticsGridPalette.HeaderTextGreen,
                StatisticsGridPalette.HeaderTextBlue))));
        style.Setters.Add(new Setter(Control.BorderBrushProperty,
            new SolidColorBrush(Color.FromRgb(76, 91, 108))));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
        return style;
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (T item in source) target.Add(item);
    }
}
