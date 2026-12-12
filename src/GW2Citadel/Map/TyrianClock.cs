using System;

namespace GW2Citadel.Map;

public static class TyrianClock
{
    public static string GetPhase(DateTimeOffset utc)
    {
        double minute = utc.UtcDateTime.TimeOfDay.TotalMinutes % 120d;
        if (minute < 5) return "Dawn";
        if (minute < 75) return "Day";
        if (minute < 80) return "Dusk";
        return "Night";
    }
}
