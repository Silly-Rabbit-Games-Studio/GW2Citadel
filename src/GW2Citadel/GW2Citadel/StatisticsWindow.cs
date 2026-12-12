using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GW2Citadel.Modules;
using GW2Citadel.Statistics;

namespace GW2Citadel;

public sealed class StatisticsWindow : Window
{
    private readonly OwnedStatisticsProvider _provider;
    private readonly CombatModule _combatModule = new();
    private readonly HealingModule _healingModule = new();
    private readonly BoonModule _boonModule = new();
    private readonly TabControl _tabs = new();
    private readonly Dictionary<StatisticsTab, DataGrid> _grids = new();
    private readonly TextBlock _status;
    public PersonalCombatPanel Personal { get; } = new();
    private readonly DispatcherTimer _encounterTimer;
    private readonly DispatcherTimer _refreshTimer;
    private TimeSpan _encounterTimeout = TimeSpan.FromMinutes(5);
    private bool _dirty;

    public ColumnDetailLevel ColumnDetail { get; private set; }
    public bool DetailedColumns => ColumnDetail == ColumnDetailLevel.Detailed;

    public ObservableCollection<CombatRow> Combat { get; } = new();
    public ObservableCollection<HealingRow> Healing { get; } = new();
    public ObservableCollection<BoonRow> Boons { get; } = new();
    public ObservableCollection<BoonRow> BoonUptime { get; } = new();
    public ObservableCollection<NpcRow> Npcs { get; } = new();
    public ObservableCollection<NpcRow> Siege { get; } = new();
    public ObservableCollection<RealTimeRow> RealTime { get; } = new();

    public StatisticsWindow(
        OwnedStatisticsProvider provider,
        double left,
        double top,
        ColumnDetailLevel columnDetail = ColumnDetailLevel.Essential)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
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
        _tabs.Items.Add(MakeTab(StatisticsTab.Combat, "ARC DAMAGE", Combat,
            ("Player", "Player"), ("Profession", "Profession"), ("Target", "Target"),
            ("Damage", "Damage"), ("DPS", "Dps")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Healing, "HEALING", Healing,
            ("Healer", "Player"), ("Healed", "Target"), ("Profession", "Profession"),
            ("Healing skill/effect", "Skill"), ("Healing", "Healing"),
            ("HPS", "Hps"), ("Revives", "Revives")));
        _tabs.Items.Add(MakeTab(StatisticsTab.Boons, "BOONS", Boons,
            ("Player", "Player"), ("Profession", "Profession"),
            // Live: seconds left for each boon, stacks for Might and Stability.
            ("Quick s", "Quickness"), ("Alac s", "Alacrity"), ("Might ×", "Might"),
            ("Prot s", "Protection"), ("Fury s", "Fury"), ("Regen s", "Regeneration"),
            ("Resol s", "Resolution"), ("Vigor s", "Vigor"), ("Stab ×", "Stability"),
            ("Aegis s", "Aegis"), ("Swift s", "Swiftness"), ("Resist s", "Resistance")));
        // Whole-fight view: % of the fight each boon was up (average stacks for Might and Stability).
        _tabs.Items.Add(MakeTab(StatisticsTab.BoonUptime, "BOON UPTIME", BoonUptime,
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
            Text = _provider.StatusText,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 202)),
            FontSize = 11,
            Margin = new Thickness(6, 8, 6, 0)
        };
        _tabs.Items.Add(new TabItem { Header = "COMBAT METER", Content = new ScrollViewer {
            Content = Personal, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        _tabs.SelectionChanged += (_, _) => _status.Visibility =
            _tabs.SelectedIndex == (int)StatisticsTab.Personal ? Visibility.Collapsed : Visibility.Visible;
        Select(StatisticsTab.Personal);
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
            if (_provider.ShouldReset(DateTimeOffset.UtcNow, _encounterTimeout))
                ResetEncounter();
        };
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) =>
        {
            // Re-render while boons are up so their columns disappear when they run out.
            if (!_dirty && _activeBoons.Count == 0) return;
            _dirty = false;
            Render(_provider.CreateSnapshot());
        };
        _provider.SnapshotChanged += OnSnapshotChanged;
        _provider.StatusChanged += OnStatusChanged;
        Render(_provider.CreateSnapshot());
        RenderStatus(_provider.Status);
        _encounterTimer.Start();
        _refreshTimer.Start();
        Closed += (_, _) =>
        {
            _encounterTimer.Stop();
            _refreshTimer.Stop();
            Personal.Shutdown();
            _provider.SnapshotChanged -= OnSnapshotChanged;
            _provider.StatusChanged -= OnStatusChanged;
        };
    }

    public void Select(StatisticsTab tab) => _tabs.SelectedIndex = (int)tab;

    public void SetColumnDetail(ColumnDetailLevel level)
    {
        bool summonsChanged = (ColumnDetail == ColumnDetailLevel.Detailed) != (level == ColumnDetailLevel.Detailed);
        ColumnDetail = Enum.IsDefined(level) ? level : ColumnDetailLevel.Essential;
        if (summonsChanged && _provider is not null) _dirty = true;
        foreach ((StatisticsTab tab, DataGrid grid) in _grids)
        foreach (DataGridColumn column in grid.Columns)
            column.Visibility = ColumnVisibilityPolicy.IsVisible(tab, column.SortMemberPath, ColumnDetail)
                ? Visibility.Visible
                : Visibility.Collapsed;
        Width = Math.Min(SystemParameters.WorkArea.Width, ColumnVisibilityPolicy.PreferredWidth(ColumnDetail));
        ApplyLiveBoonColumns();
    }

    private IReadOnlySet<string> _activeBoons = new HashSet<string>();

    // BOONS tab: a boon column shows up when someone has that boon and goes away when it runs out.
    private void ApplyLiveBoonColumns()
    {
        if (!_grids.TryGetValue(StatisticsTab.Boons, out DataGrid? grid)) return;
        foreach (DataGridColumn column in grid.Columns)
        {
            string property = column.SortMemberPath;
            bool show = BoonColumnPolicy.IsVisible(property, _activeBoons) &&
                ColumnVisibilityPolicy.IsVisible(StatisticsTab.Boons, property, ColumnDetail);
            column.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void SetDetailedColumns(bool show) =>
        SetColumnDetail(show ? ColumnDetailLevel.Detailed : ColumnDetailLevel.Essential);

    public void SetEncounterTimeout(int minutes)
    {
        _encounterTimeout = TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 30));
    }

    public void ResetEncounter()
    {
        _provider.Reset(DateTimeOffset.UtcNow);
        Render(_provider.CreateSnapshot());
    }

    public void ClearRealTimeFeed()
    {
        _provider.ClearRealTime();
        Render(_provider.CreateSnapshot());
    }

    public void Render(OwnedStatisticsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Replace(Combat, _combatModule.Render(snapshot, showSummons: ColumnDetail == ColumnDetailLevel.Detailed));
        Replace(Healing, _healingModule.Render(snapshot));
        Replace(Boons, _boonModule.Render(snapshot));
        Replace(BoonUptime, StatisticsProjection.Boons(snapshot.Encounter));
        _activeBoons = snapshot.Encounter.ActiveBoons;
        ApplyLiveBoonColumns();
        Replace(Npcs, StatisticsProjection.Npcs(snapshot.Encounter));
        Replace(Siege, StatisticsProjection.Siege(snapshot.Encounter));
        Replace(RealTime, snapshot.RealTime.Select(x => new RealTimeRow(
            x.Time.ToLocalTime().ToString("HH:mm:ss"), x.Source, x.Category,
            x.Actor, x.Target, x.Summary, x.Status)).ToArray());
    }

    private void OnSnapshotChanged(OwnedStatisticsSnapshot _)
    {
        Dispatcher.BeginInvoke((Action)(() => _dirty = true));
    }

    private void OnStatusChanged(OwnedProviderStatus status)
    {
        Dispatcher.BeginInvoke((Action)(() => RenderStatus(status)));
    }

    private void RenderStatus(OwnedProviderStatus status)
    {
        _status.Text = OwnedStatisticsProvider.StatusTextFor(status);
        _status.Foreground = new SolidColorBrush(status switch
        {
            OwnedProviderStatus.Connected => Color.FromRgb(92, 201, 132),
            OwnedProviderStatus.ProtocolMismatch => Color.FromRgb(217, 90, 90),
            _ => Color.FromRgb(230, 185, 92)
        });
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
