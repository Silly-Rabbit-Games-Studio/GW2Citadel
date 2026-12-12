using System.Collections.Generic;
using GW2Citadel.Statistics;

namespace GW2Citadel.Modules;

public sealed class CombatModule : IOverlayModule
{
	public string Id => "combat";

	public string DisplayName => "Combat";

	public bool IsEnabled { get; set; } = true;

	public IReadOnlyList<CombatRow> Render(OwnedStatisticsSnapshot snapshot, bool showSummons = false) =>
		StatisticsProjection.Combat(snapshot.Encounter, showSummons);
}
