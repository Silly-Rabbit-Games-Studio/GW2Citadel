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
using GW2Citadel.Core;
using GW2Citadel.Statistics;

namespace GW2Citadel;

public sealed class StatisticsWindow : Window
{
	private TimeSpan _encounterTimeout = TimeSpan.FromMinutes(5L);

	private static readonly Dictionary<uint, string> TrackedBoons = new Dictionary<uint, string>
	{
		[1187u] = "Quickness",
		[30328u] = "Alacrity",
		[740u] = "Might",
		[717u] = "Protection",
		[725u] = "Fury",
		[718u] = "Regeneration",
		[873u] = "Resolution",
		[726u] = "Vigor",
		[1122u] = "Stability",
		[743u] = "Aegis",
		[719u] = "Swiftness",
		[26980u] = "Resistance"
	};

	private readonly TabControl _tabs;

	private readonly List<DataGrid> _grids = new List<DataGrid>();

	private readonly TextBlock _status;

	private readonly Dictionary<ulong, (string Name, string Profession, string Target, long Damage)> _damage = new Dictionary<ulong, (string, string, string, long)>();

	private readonly Dictionary<ulong, (string Name, string Type, long DamageTaken)> _npcs = new Dictionary<ulong, (string, string, long)>();

	private readonly Dictionary<ulong, (string Name, string Profession, long Healing)> _healing = new Dictionary<ulong, (string, string, long)>();

	private readonly Dictionary<ulong, string> _lastHealingSkill = new Dictionary<ulong, string>();

	private readonly Dictionary<ulong, (string Name, string Profession)> _agents = new Dictionary<ulong, (string, string)>();

	private readonly Dictionary<ulong, uint> _agentTeams = new Dictionary<ulong, uint>();

	private readonly Dictionary<ushort, ulong> _playerInstances = new Dictionary<ushort, ulong>();

	private readonly Dictionary<(ulong Agent, string Boon), long> _boonDuration = new Dictionary<(ulong, string), long>();

	private readonly DispatcherTimer _encounterTimer;

	private readonly DispatcherTimer _uiRefreshTimer;

	private bool _rowsDirty;

	private uint? _friendlyTeam;

	private long _firstCombatTime;

	private long _lastEventTime;

	private DateTime _lastCombatActivityUtc;

	public bool DetailedColumns { get; private set; }

	public ObservableCollection<CombatRow> Combat { get; } = new ObservableCollection<CombatRow>();

	public ObservableCollection<HealingRow> Healing { get; } = new ObservableCollection<HealingRow>();

	public ObservableCollection<BoonRow> Boons { get; } = new ObservableCollection<BoonRow>();

	public ObservableCollection<NpcRow> Npcs { get; } = new ObservableCollection<NpcRow>();

	public ObservableCollection<NpcRow> Siege { get; } = new ObservableCollection<NpcRow>();

	public StatisticsWindow(double left, double top)
	{
		//IL_05f0: Unknown result type (might be due to invalid IL or missing references)
		//IL_05f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_0607: Expected O, but got Unknown
		//IL_062a: Unknown result type (might be due to invalid IL or missing references)
		//IL_062f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0647: Expected O, but got Unknown
		base.Title = "GW2Citadel Statistics";
		base.Width = 540.0;
		base.Height = 285.0;
		base.Left = left;
		base.Top = top;
		base.Topmost = true;
		base.ShowInTaskbar = false;
		base.WindowStyle = WindowStyle.None;
		base.AllowsTransparency = true;
		base.Background = Brushes.Transparent;
		_tabs = new TabControl
		{
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0.0)
		};
		_tabs.Items.Add(MakeTab("COMBAT", Combat, new(string, string)[5]
		{
			("Player", "Player"),
			("Profession", "Profession"),
			("Target", "Target"),
			("Damage", "Damage"),
			("DPS", "Dps")
		}));
		_tabs.Items.Add(MakeTab("HEALING", Healing, new(string, string)[6]
		{
			("Player", "Player"),
			("Profession", "Profession"),
			("Healing skill/effect", "Skill"),
			("Healing", "Healing"),
			("HPS", "Hps"),
			("Revives", "Revives")
		}));
		_tabs.Items.Add(MakeTab("BOONS", Boons, new(string, string)[14]
		{
			("Player", "Player"),
			("Profession", "Profession"),
			("Quick %", "Quickness"),
			("Alac %", "Alacrity"),
			("Might", "Might"),
			("Prot %", "Protection"),
			("Fury %", "Fury"),
			("Regen %", "Regeneration"),
			("Resol %", "Resolution"),
			("Vigor %", "Vigor"),
			("Stab", "Stability"),
			("Aegis %", "Aegis"),
			("Swift %", "Swiftness"),
			("Resist %", "Resistance")
		}));
		_tabs.Items.Add(MakeTab("NPCS", Npcs, new(string, string)[3]
		{
			("NPC", "Npc"),
			("Type", "Type"),
			("Damage taken", "DamageTaken")
		}));
		_tabs.Items.Add(MakeTab("SIEGE", Siege, new(string, string)[3]
		{
			("WvW weapon", "Npc"),
			("Type", "Type"),
			("Damage taken", "DamageTaken")
		}));
		_status = new TextBlock
		{
			Text = "Waiting for the GW2Citadel arcDPS bridge. Rows will appear automatically.",
			Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 202)),
			FontSize = 11.0,
			Margin = new Thickness(6.0, 8.0, 6.0, 0.0)
		};
		DockPanel dockPanel = new DockPanel();
		DockPanel.SetDock(_status, Dock.Bottom);
		dockPanel.Children.Add(_status);
		dockPanel.Children.Add(_tabs);
		base.Content = new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(235, 22, 28, 37)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(110, 230, 185, 92)),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(10.0),
			Child = dockPanel
		};
		base.MouseLeftButtonDown += delegate(object _, MouseButtonEventArgs e)
		{
			if (e.LeftButton == MouseButtonState.Pressed && !(e.OriginalSource is DataGridCell))
			{
				try
				{
					DragMove();
				}
				catch
				{
				}
			}
		};
		_encounterTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromSeconds(1L)
		};
		_encounterTimer.Tick += delegate
		{
			if (_lastCombatActivityUtc != default(DateTime) && DateTime.UtcNow - _lastCombatActivityUtc >= _encounterTimeout)
			{
				ResetEncounter();
			}
		};
		_encounterTimer.Start();
		_uiRefreshTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(500L, 0L)
		};
		_uiRefreshTimer.Tick += delegate
		{
			if (_rowsDirty)
			{
				_rowsDirty = false;
				RefreshRows();
			}
		};
		_uiRefreshTimer.Start();
		base.Closed += delegate
		{
			_encounterTimer.Stop();
			_uiRefreshTimer.Stop();
		};
	}

	public void Select(StatisticsTab tab)
	{
		_tabs.SelectedIndex = (int)tab;
	}

	public void SetDetailedColumns(bool show)
	{
		DetailedColumns = show;
		foreach (DataGrid grid in _grids)
		{
			foreach (DataGridColumn column in grid.Columns)
			{
				bool flag;
				switch (column.SortMemberPath)
				{
				case "Damage":
				case "Player":
				case "Dps":
				case "Hps":
				case "Npc":
				case "Profession":
				case "Healing":
				case "Quickness":
				case "Alacrity":
				case "Might":
				case "Type":
				case "DamageTaken":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				bool flag2 = flag;
				column.Visibility = ((!(show || flag2)) ? Visibility.Collapsed : Visibility.Visible);
			}
		}
		base.Width = (show ? 760 : 540);
		_status.Text = (show ? "Detailed columns are visible." : "Simple view: player essentials only.");
	}

	public void SetEncounterTimeout(int minutes)
	{
		_encounterTimeout = TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 30));
		_status.Text = $"Automatic encounter reset: {(int)_encounterTimeout.TotalMinutes} minutes without combat.";
	}

	public void SetBridgeStatus(bool connected, string message)
	{
		_status.Text = message;
		_status.Foreground = new SolidColorBrush(connected ? Color.FromRgb(92, 201, 132) : Color.FromRgb(230, 185, 92));
	}

	public void SetHealingProviderStatus(bool connected, string message)
	{
		if (connected)
		{
			_status.Text = message;
		}
	}

	public void ApplyHealingProviderEvent(JsonElement message)
	{
		if (!message.TryGetProperty("type", out var value) || value.GetString() != "HealingEvent")
		{
			return;
		}
		JsonElement value2;
		int num = (message.TryGetProperty("amount", out value2) ? value2.GetInt32() : 0);
		if (num > 0 && message.TryGetProperty("targetId", out var value3) && value3.TryGetUInt64(out var value4))
		{
			JsonElement value5;
			string text = (message.TryGetProperty("targetName", out value5) ? value5.GetString() : null);
			JsonElement value6;
			uint num2 = (message.TryGetProperty("targetProfession", out value6) ? value6.GetUInt32() : 0u);
			JsonElement value7;
			uint elite = (message.TryGetProperty("targetElite", out value7) ? value7.GetUInt32() : 0u);
			string item = ((num2 >= 1 && num2 <= 9) ? ProfessionCatalog.Display(num2, elite) : "NPC Pet/Summon");
			string item2 = ((string.IsNullOrWhiteSpace(text) || text == "0") ? "Healing recipient" : text);
			_agents[value4] = (item2, item);
			(string, string, long) valueOrDefault = _healing.GetValueOrDefault(value4, (item2, item, 0L));
			_healing[value4] = (item2, item, valueOrDefault.Item3 + num);
			_lastHealingSkill[value4] = (message.TryGetProperty("skillName", out var value8) ? (value8.GetString() ?? "Healing effect") : "Healing effect");
			JsonElement value9;
			long num3 = (long)(message.TryGetProperty("time", out value9) ? value9.GetUInt64() : 0);
			if (_firstCombatTime == 0L)
			{
				_firstCombatTime = num3;
			}
			_lastEventTime = Math.Max(_lastEventTime, num3);
			_lastCombatActivityUtc = DateTime.UtcNow;
			MarkRowsDirty();
		}
	}

	public void ApplyBridgeEvent(JsonElement message)
	{
		if (!message.TryGetProperty("type", out var value))
		{
			return;
		}
		JsonElement value2;
		if (string.Equals(value.GetString(), "CombatEvent", StringComparison.OrdinalIgnoreCase))
		{
			if (!message.TryGetProperty("data", out value2))
			{
				return;
			}
		}
		else if (!string.Equals(value.GetString(), "combat", StringComparison.OrdinalIgnoreCase) || !message.TryGetProperty("combat", out value2))
		{
			return;
		}
		value2.TryGetProperty("src", out var value3);
		value2.TryGetProperty("dst", out var value4);
		if (!value2.TryGetProperty("ev", out var value5) || value5.ValueKind != JsonValueKind.Object)
		{
			RegisterAgentUpdate(value3, value4);
			MarkRowsDirty();
			return;
		}
		JsonElement value6;
		ushort value7;
		ushort instanceId = (ushort)((value5.TryGetProperty("src_instid", out value6) && value6.TryGetUInt16(out value7)) ? value7 : 0);
		JsonElement value8;
		ushort value9;
		ushort instanceId2 = (ushort)((value5.TryGetProperty("dst_instid", out value8) && value8.TryGetUInt16(out value9)) ? value9 : 0);
		RegisterAgent(value3, instanceId);
		RegisterAgent(value4, instanceId2);
		JsonElement value10;
		bool num = value5.TryGetProperty("is_statechange", out value10) && value10.GetByte() != 0;
		JsonElement value11;
		bool flag = value5.TryGetProperty("is_activation", out value11) && value11.GetByte() != 0;
		JsonElement value12;
		long num2 = (long)(value5.TryGetProperty("time", out value12) ? value12.GetUInt64() : 0);
		JsonElement value13;
		int num3 = (value5.TryGetProperty("value", out value13) ? value13.GetInt32() : 0);
		JsonElement value14;
		int num4 = (value5.TryGetProperty("buff_dmg", out value14) ? value14.GetInt32() : 0);
		JsonElement value15;
		bool flag2 = value5.TryGetProperty("buff", out value15) && value15.GetByte() != 0;
		JsonElement value16;
		uint key = (value5.TryGetProperty("skillid", out value16) ? value16.GetUInt32() : 0u);
		bool flag3 = false;
		if (flag2 && TrackedBoons.TryGetValue(key, out string value17) && TryBoonTarget(value4, value5, out var id))
		{
			JsonElement value18;
			uint num5 = (value5.TryGetProperty("overstack_value", out value18) ? value18.GetUInt32() : 0u);
			long num6 = Math.Max(0L, num3 - num5);
			if (num6 > 0)
			{
				_boonDuration[(id, value17)] = _boonDuration.GetValueOrDefault((id, value17)) + num6;
				flag3 = true;
			}
		}
		if (!num && !flag && TryCombatActor(value3, value5, out var id2) && _agents.TryGetValue(id2, out (string, string) value19))
		{
			int num7 = (flag2 ? Math.Max(0, num4) : Math.Max(0, num3));
			int num8 = (flag2 ? Math.Max(0, -num4) : Math.Max(0, -num3));
			if (num7 > 0)
			{
				string text = "NPC/Enemy";
				if (TryCombatTarget(value4, value5, out var id3) && _agents.TryGetValue(id3, out (string, string) value20))
				{
					object obj;
					if (!string.IsNullOrWhiteSpace(value20.Item1))
					{
						(obj, _) = value20;
					}
					else
					{
						obj = "NPC/Enemy";
					}
					text = (string)obj;
					if (value20.Item2 == "NPC/Creature")
					{
						string item = ClassifyNpc(text);
						(string, string, long) valueOrDefault = _npcs.GetValueOrDefault(id3, (text, item, 0L));
						_npcs[id3] = (text, valueOrDefault.Item2, valueOrDefault.Item3 + num7);
					}
				}
				(string, string, string, long) valueOrDefault2 = _damage.GetValueOrDefault(id2, (value19.Item1, value19.Item2, text, 0L));
				_damage[id2] = (value19.Item1, value19.Item2, text, valueOrDefault2.Item4 + num7);
				flag3 = true;
			}
			if (num8 > 0 && TryBoonTarget(value4, value5, out var id4) && _agents.TryGetValue(id4, out (string, string) value21))
			{
				(string, string, long) valueOrDefault3 = _healing.GetValueOrDefault(id4, (value21.Item1, value21.Item2, 0L));
				_healing[id4] = (value21.Item1, value21.Item2, valueOrDefault3.Item3 + num8);
				flag3 = true;
			}
		}
		if (flag3)
		{
			if (_firstCombatTime == 0L)
			{
				_firstCombatTime = num2;
			}
			_lastEventTime = Math.Max(_lastEventTime, num2);
			_lastCombatActivityUtc = DateTime.UtcNow;
			MarkRowsDirty();
		}
	}

	private void RegisterAgent(JsonElement agent, ushort instanceId)
	{
		if (agent.ValueKind != JsonValueKind.Object || !TryAgentId(agent, out var id))
		{
			return;
		}
		JsonElement value;
		uint num = (agent.TryGetProperty("prof", out value) ? value.GetUInt32() : 0u);
		if ((num < 1 || num > 9) ? true : false)
		{
			if (instanceId != 0 && _agents.ContainsKey(id))
			{
				_playerInstances[instanceId] = id;
			}
			return;
		}
		JsonElement value2;
		uint elite = (agent.TryGetProperty("elite", out value2) ? value2.GetUInt32() : 0u);
		JsonElement value3;
		string text = (agent.TryGetProperty("name", out value3) ? value3.GetString() : null);
		JsonElement value4;
		bool flag = agent.TryGetProperty("self", out value4) && value4.GetByte() != 0;
		JsonElement value5;
		uint num2 = (agent.TryGetProperty("team", out value5) ? value5.GetUInt32() : 0u);
		if (num2 != 0)
		{
			_agentTeams[id] = num2;
		}
		if (flag && num2 != 0)
		{
			_friendlyTeam = num2;
			RefreshFallbackNames();
		}
		object obj;
		if (_agents.TryGetValue(id, out (string, string) value6))
		{
			(obj, _) = value6;
		}
		else
		{
			obj = null;
		}
		string text2 = (string)obj;
		string text3;
		if (!flag && _friendlyTeam.HasValue && num2 != 0 && !IsFriendlyTeam(num2))
		{
			text3 = "Enemy";
		}
		else if (!ActorIdentityResolver.IsPlaceholder(text))
		{
			text3 = text!;
		}
		else
		{
			bool flag2 = !string.IsNullOrWhiteSpace(text2);
			if (flag2)
			{
				bool flag3 = ((text2 == "Enemy" || text2 == "Player") ? true : false);
				flag2 = !flag3;
			}
			text3 = (flag2 ? text2 : (flag ? "Player" : (IsFriendlyTeam(num2) ? "Ally" : "Enemy")));
		}
		string item = text3;
		_agents[id] = (item, ProfessionCatalog.Display(num, elite));
		UpdateAccumulatedIdentity(id);
		if (instanceId != 0)
		{
			_playerInstances[instanceId] = id;
		}
	}

	private void RegisterAgentUpdate(JsonElement source, JsonElement destination)
	{
		if (!TryAgentId(source, out var id) || destination.ValueKind != JsonValueKind.Object)
		{
			return;
		}
		JsonElement value;
		uint num = (destination.TryGetProperty("prof", out value) ? value.GetUInt32() : 0u);
		if ((num >= 1 && num <= 9) || 1 == 0)
		{
			JsonElement value2;
			uint elite = (destination.TryGetProperty("elite", out value2) ? value2.GetUInt32() : 0u);
			JsonElement value3;
			string text = (source.TryGetProperty("name", out value3) ? value3.GetString() : null);
			JsonElement value4;
			bool flag = destination.TryGetProperty("self", out value4) && value4.GetByte() != 0;
			JsonElement value5;
			uint num2 = (source.TryGetProperty("team", out value5) ? value5.GetUInt32() : 0u);
			if (num2 != 0)
			{
				_agentTeams[id] = num2;
			}
			if (flag && num2 != 0)
			{
				_friendlyTeam = num2;
			}
			string item = (!flag && _friendlyTeam.HasValue && num2 != 0 && !IsFriendlyTeam(num2))
				? "Enemy"
				: (!ActorIdentityResolver.IsPlaceholder(text) ? text! : (flag ? "Player" : (IsFriendlyTeam(num2) ? "Ally" : "Enemy")));
			_agents[id] = (item, ProfessionCatalog.Display(num, elite));
			UpdateAccumulatedIdentity(id);
			if (destination.TryGetProperty("id", out var value6) && value6.TryGetUInt64(out var value7) && value7 != 0 && value7 <= 65535)
			{
				_playerInstances[(ushort)value7] = id;
			}
			if (flag)
			{
				RefreshFallbackNames();
			}
		}
	}

	private bool IsFriendlyTeam(uint team)
	{
		if (team != 0 && _friendlyTeam.HasValue)
		{
			return team == _friendlyTeam.Value;
		}
		return false;
	}

	private void RefreshFallbackNames()
	{
		ulong[] array = _agents.Keys.ToArray();
		foreach (ulong num in array)
		{
			(string, string) tuple = _agents[num];
			var (text, _) = tuple;
			if ((text == "Enemy" || (text != null && text.Length == 0) || text == "Ally") ? true : false)
			{
				uint valueOrDefault = _agentTeams.GetValueOrDefault(num);
				_agents[num] = (IsFriendlyTeam(valueOrDefault) ? "Ally" : "Enemy", tuple.Item2);
				UpdateAccumulatedIdentity(num);
			}
		}
	}

	private void UpdateAccumulatedIdentity(ulong id)
	{
		if (_agents.TryGetValue(id, out (string, string) value))
		{
			if (_damage.TryGetValue(id, out (string, string, string, long) value2))
			{
				_damage[id] = (value.Item1, value.Item2, value2.Item3, value2.Item4);
			}
			if (_healing.TryGetValue(id, out (string, string, long) value3))
			{
				_healing[id] = (value.Item1, value.Item2, value3.Item3);
			}
		}
	}

	private bool TryCombatActor(JsonElement source, JsonElement ev, out ulong id)
	{
		if (TryAgentId(source, out id) && _agents.ContainsKey(id))
		{
			return true;
		}
		if (ev.TryGetProperty("src_instid", out var value) && value.TryGetUInt16(out var value2) && _playerInstances.TryGetValue(value2, out id))
		{
			return true;
		}
		return TryOwnedNpc(source, ev, "src_master_instid", out id);
	}

	private bool TryCombatTarget(JsonElement target, JsonElement ev, out ulong id)
	{
		if (TryAgentId(target, out id) && _agents.ContainsKey(id))
		{
			return true;
		}
		if (TryOwnedNpc(target, ev, "dst_master_instid", out id))
		{
			return true;
		}
		if (!TryAgentId(target, out id))
		{
			return false;
		}
		JsonElement value;
		string text = (target.TryGetProperty("name", out value) ? value.GetString() : null);
		if (ActorIdentityResolver.IsPlaceholder(text))
		{
			return false;
		}
		_agents[id] = (text, "NPC/Creature");
		return true;
	}

	private bool TryOwnedNpc(JsonElement npc, JsonElement ev, string masterProperty, out ulong id)
	{
		id = 0uL;
		if (!ev.TryGetProperty(masterProperty, out var value) || !value.TryGetUInt16(out var value2) || !_playerInstances.TryGetValue(value2, out var value3) || !_agents.TryGetValue(value3, out (string, string) value4) || !TryAgentId(npc, out id))
		{
			return false;
		}
		JsonElement value5;
		string text = (npc.TryGetProperty("name", out value5) ? value5.GetString() : null);
		_agents[id] = (ActorIdentityResolver.IsPlaceholder(text) ? "NPC Pet/Summon" : text!, "NPC Pet/Summon - " + value4.Item2);
		return true;
	}

	private bool TryBoonTarget(JsonElement target, JsonElement ev, out ulong id)
	{
		if (TryAgentId(target, out id) && _agents.ContainsKey(id))
		{
			return true;
		}
		return TryOwnedNpc(target, ev, "dst_master_instid", out id);
	}

	private static bool TryAgentId(JsonElement agent, out ulong id)
	{
		id = 0uL;
		if (agent.ValueKind == JsonValueKind.Object && agent.TryGetProperty("id", out var value))
		{
			return value.TryGetUInt64(out id);
		}
		return false;
	}

	private void RefreshRows()
	{
		double seconds = Math.Max(1.0, (double)(_lastEventTime - _firstCombatTime) / 1000.0);
		Combat.Clear();
		foreach (var item in _damage.Values.OrderByDescending<(string, string, string, long), long>(((string Name, string Profession, string Target, long Damage) x) => x.Damage))
		{
			if (!string.IsNullOrWhiteSpace(item.Item1))
			{
				Combat.Add(new CombatRow(item.Item1, item.Item2, item.Item3, (int)Math.Min(2147483647L, item.Item4), (double)item.Item4 / seconds));
			}
		}
		Healing.Clear();
		foreach (var entry in _healing.Values.OrderByDescending<(string, string, long), long>(((string Name, string Profession, long Healing) x) => x.Healing))
		{
			if (!string.IsNullOrWhiteSpace(entry.Item1))
			{
				Healing.Add(new HealingRow(entry.Item1, entry.Item2, _lastHealingSkill.FirstOrDefault<KeyValuePair<ulong, string>>((KeyValuePair<ulong, string> x) => _healing.TryGetValue(x.Key, out (string, string, long) value) && value.Item1 == entry.Item1).Value ?? "Healing effect", (int)Math.Min(2147483647L, entry.Item3), (double)entry.Item3 / seconds, 0));
			}
		}
		Boons.Clear();
		ulong id;
		foreach (KeyValuePair<ulong, (string, string)> item2 in _agents.OrderBy<KeyValuePair<ulong, (string, string)>, string>((KeyValuePair<ulong, (string Name, string Profession)> x) => x.Value.Name))
		{
			id = item2.Key;
			(string, string) tuple2 = item2.Value;
			if (!string.IsNullOrWhiteSpace(tuple2.Item1))
			{
				double[] array = new double[12]
				{
					Value("Quickness", 100.0),
					Value("Alacrity", 100.0),
					Value("Might", 25.0),
					Value("Protection", 100.0),
					Value("Fury", 100.0),
					Value("Regeneration", 100.0),
					Value("Resolution", 100.0),
					Value("Vigor", 100.0),
					Value("Stability", 25.0),
					Value("Aegis", 100.0),
					Value("Swiftness", 100.0),
					Value("Resistance", 100.0)
				};
				if (array.Any((double value) => value > 0.0))
				{
					Boons.Add(new BoonRow(tuple2.Item1, tuple2.Item2, array[0], array[1], array[2], array[3], array[4], array[5], array[6], array[7], array[8], array[9], array[10], array[11]));
				}
			}
		}
		Npcs.Clear();
		foreach (var item3 in _npcs.Values.Where(x => x.Type != "WvW Siege").OrderByDescending<(string, string, long), long>(((string Name, string Type, long DamageTaken) x) => x.DamageTaken))
		{
			Npcs.Add(new NpcRow(item3.Item1, item3.Item2, (int)Math.Min(2147483647L, item3.Item3)));
		}
		Siege.Clear();
		foreach (var item4 in from x in _npcs.Values
			where x.Type == "WvW Siege"
			orderby x.DamageTaken descending
			select x)
		{
			Siege.Add(new NpcRow(item4.Item1, item4.Item2, (int)Math.Min(2147483647L, item4.Item3)));
		}
		double Value(string name, double maximum)
		{
			return Math.Min(maximum, (double)_boonDuration.GetValueOrDefault((id, name)) / (seconds * (double)((maximum == 100.0) ? 10 : 1000)));
		}
	}

	private void MarkRowsDirty()
	{
		_rowsDirty = true;
	}

	public void ResetEncounter()
	{
		_damage.Clear();
		_npcs.Clear();
		_healing.Clear();
		_lastHealingSkill.Clear();
		_agents.Clear();
		_agentTeams.Clear();
		_playerInstances.Clear();
		_boonDuration.Clear();
		Combat.Clear();
		Healing.Clear();
		Boons.Clear();
		Npcs.Clear();
		Siege.Clear();
		_firstCombatTime = 0L;
		_lastEventTime = 0L;
		_lastCombatActivityUtc = default(DateTime);
		_friendlyTeam = null;
		_rowsDirty = false;
		_status.Text = $"Encounter cleared after {(int)_encounterTimeout.TotalMinutes} minutes without combat.";
	}

	private static string ClassifyNpc(string name)
	{
		return SiegeClassifier.IsSiege(name) ? "WvW Siege" : "NPC/Creature";
	}

	private TabItem MakeTab<T>(string title, ObservableCollection<T> rows, (string Header, string Property)[] columns)
	{
		Style style = new Style(typeof(DataGridColumnHeader));
		style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(38, 47, 59))));
		style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(230, 185, 92))));
		style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(60, 72, 87))));
		style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0.0, 0.0, 1.0, 1.0)));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 5.0, 8.0, 5.0)));
		Style style2 = new Style(typeof(DataGridCell));
		style2.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
		style2.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(232, 237, 243))));
		style2.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0.0)));
		style2.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 4.0, 8.0, 4.0)));
		Style style3 = new Style(typeof(DataGridRow));
		style3.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 28, 37))));
		style3.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(232, 237, 243))));
		DataGrid dataGrid = new DataGrid
		{
			ItemsSource = rows,
			AutoGenerateColumns = false,
			IsReadOnly = true,
			CanUserAddRows = false,
			CanUserDeleteRows = false,
			HeadersVisibility = DataGridHeadersVisibility.Column,
			Background = new SolidColorBrush(Color.FromRgb(22, 28, 37)),
			Foreground = new SolidColorBrush(Color.FromRgb(232, 237, 243)),
			AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(27, 36, 48)),
			RowBackground = new SolidColorBrush(Color.FromRgb(22, 28, 37)),
			ColumnHeaderStyle = style,
			CellStyle = style2,
			RowStyle = style3,
			GridLinesVisibility = DataGridGridLinesVisibility.None
		};
		for (int i = 0; i < columns.Length; i++)
		{
			(string, string) tuple = columns[i];
			Binding binding = new Binding(tuple.Item2);
			bool flag;
			switch (tuple.Item2)
			{
			case "Damage":
			case "Player":
			case "Target":
			case "Healing":
			case "Revives":
			case "Profession":
			case "Npc":
			case "Type":
			case "DamageTaken":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				binding.StringFormat = "N1";
			}
			else
			{
				switch (tuple.Item2)
				{
				case "Damage":
				case "DamageTaken":
				case "Healing":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (flag)
				{
					binding.StringFormat = "N0";
				}
			}
			dataGrid.Columns.Add(new DataGridTextColumn
			{
				Header = tuple.Item1,
				Binding = binding,
				SortMemberPath = tuple.Item2
			});
		}
		_grids.Add(dataGrid);
		return new TabItem
		{
			Header = title,
			Content = dataGrid,
			Foreground = new SolidColorBrush(Color.FromRgb(230, 185, 92)),
			Background = new SolidColorBrush(Color.FromRgb(38, 47, 59))
		};
	}
}
