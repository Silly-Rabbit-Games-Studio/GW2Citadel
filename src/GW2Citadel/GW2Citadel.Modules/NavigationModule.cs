namespace GW2Citadel.Modules;

public sealed class NavigationModule : IOverlayModule
{
	public string Id => "navigation";

	public string DisplayName => "Navigation";

	public bool IsEnabled { get; set; } = true;
}
