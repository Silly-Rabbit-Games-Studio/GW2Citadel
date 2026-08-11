using System.Collections.Generic;
using GW2Citadel.Statistics;

namespace GW2Citadel.Modules;

public sealed class HealingModule : IOverlayModule
{
	public string Id => "healing";

	public string DisplayName => "Healing";

	public bool IsEnabled { get; set; } = true;

	public IReadOnlyList<HealingRow> Render(OwnedStatisticsSnapshot snapshot) =>
		StatisticsProjection.Healing(snapshot.Encounter);
}
