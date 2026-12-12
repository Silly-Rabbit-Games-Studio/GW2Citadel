using System;

namespace GW2Citadel.Statistics;

public sealed record RealTimeEntry(
    long Sequence,
    DateTimeOffset Time,
    string Source,
    string Category,
    string Actor,
    string Target,
    string Summary,
    string Status);
