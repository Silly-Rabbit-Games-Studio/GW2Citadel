using GW2Citadel.Core;
using GW2Citadel.MarkerMirror;

namespace GW2Citadel;

public static class SelfCommanderPresentationPolicy
{
    public static bool ShouldShow(MumbleState state, VisibleMarkerSettings settings) =>
        state.IsConnected &&
        state.IsCommander &&
        settings.Enabled &&
        settings.Commanders;
}
