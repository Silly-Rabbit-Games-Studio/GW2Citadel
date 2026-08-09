using System;

namespace GW2Citadel.Map;

public static class MapModeClassifier
{
    public static MapMode Classify(MapMetadata map) => map.Type switch
    {
        "Pvp" => MapMode.Pvp,
        "Center" or "RedHome" or "BlueHome" or "GreenHome" or "EdgeOfTheMists" => MapMode.Wvw,
        _ => MapMode.Pve
    };
}
