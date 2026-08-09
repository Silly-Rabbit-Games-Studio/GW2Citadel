namespace GW2Citadel;

public sealed record RealTimeRow(
    string Time,
    string Source,
    string Category,
    string Actor,
    string Target,
    string Summary,
    string Status);
