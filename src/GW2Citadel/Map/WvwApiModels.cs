namespace GW2Citadel.Map;

public sealed record WvwAccountContext(
    int WorldId,
    string WorldName,
    int WvwRank,
    int TeamId = 0,
    string TeamName = "",
    string GuildId = "")
{
    public int MatchmakingId => TeamId > 0 ? TeamId : WorldId;
    public string DisplayTeamName => !string.IsNullOrWhiteSpace(TeamName)
        ? TeamName
        : TeamId > 0 ? $"WvW Team {TeamId}" : WorldName;
}
