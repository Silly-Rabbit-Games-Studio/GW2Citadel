using System;

namespace GW2Citadel.Map;

public static class MapModeClassifier
{
    public static MapMode Classify(MapMetadata map) => map.Type switch
    {
        "Pvp" => MapMode.Pvp,
        "JumpPuzzle" when map.ContinentId == 2 && map.Id == 899 => MapMode.Wvw,
        "Center" or "RedHome" or "BlueHome" or "GreenHome" or "EdgeOfTheMists" => MapMode.Wvw,
        _ => MapMode.Pve
    };
}
