namespace GW2Citadel.Map;

public sealed record WvwMatchChoice(string MatchId, int RedTeamId, int BlueTeamId, int GreenTeamId)
{
    public string RedTeamName => WvwApiClient.TeamName(RedTeamId);
    public string BlueTeamName => WvwApiClient.TeamName(BlueTeamId);
    public string GreenTeamName => WvwApiClient.TeamName(GreenTeamId);
    public int LookupTeamId => RedTeamId;
    public string DisplayName => $"{MatchId}  |  Red: {RedTeamName}, Blue: {BlueTeamName}, Green: {GreenTeamName}";
}

public sealed record WvwAccountContext(
    int WorldId,
    string WorldName,
    int WvwRank,
    int TeamId = 0,
    string TeamName = "",
    string GuildId = "")
{
    // Legacy home worlds can be listed in unrelated matches after world restructuring.
    public int MatchmakingId => TeamId;
    public string DisplayTeamName => !string.IsNullOrWhiteSpace(TeamName)
        ? TeamName
        : TeamId > 0 ? $"WvW Team {TeamId}" : "WvW team unavailable";
}
