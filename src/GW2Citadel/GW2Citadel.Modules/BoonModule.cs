using System.Collections.Generic;
using GW2Citadel.Statistics;

namespace GW2Citadel.Modules;

public sealed class BoonModule : IOverlayModule
{
	public string Id => "boons";

	public string DisplayName => "Boons";

	public bool IsEnabled { get; set; } = true;

	public IReadOnlyList<BoonRow> Render(OwnedStatisticsSnapshot snapshot) =>
		StatisticsProjection.LiveBoons(snapshot.Encounter);
}
