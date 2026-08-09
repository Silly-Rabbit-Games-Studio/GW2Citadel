namespace GW2Citadel.Modules;

public sealed class CombatModule : IOverlayModule
{
	public string Id => "combat";

	public string DisplayName => "Combat";

	public bool IsEnabled { get; set; } = true;
}
