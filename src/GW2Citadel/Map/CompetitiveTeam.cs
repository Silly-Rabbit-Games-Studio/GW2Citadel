namespace GW2Citadel.Map;

public enum CompetitiveTeam { None, Red, Green, Blue }

public static class CompetitiveTeamRules
{
    public static bool IsValid(MapMode mode, CompetitiveTeam team) => mode switch
    {
        MapMode.Wvw => team is CompetitiveTeam.Red or CompetitiveTeam.Green or CompetitiveTeam.Blue,
        MapMode.Pvp => team is CompetitiveTeam.Red or CompetitiveTeam.Blue,
        _ => team == CompetitiveTeam.None
    };
}
