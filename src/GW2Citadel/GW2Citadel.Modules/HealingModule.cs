namespace GW2Citadel.Modules;

public sealed class HealingModule : IOverlayModule
{
	public string Id => "healing";

	public string DisplayName => "Healing";

	public bool IsEnabled { get; set; } = true;
}
