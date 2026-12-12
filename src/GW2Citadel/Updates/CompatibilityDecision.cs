using System;
using System.Collections.Generic;
using System.Globalization;

namespace GW2Citadel.Updates;

public enum ComponentState
{
    Compatible,
    Pending,
    Blocked
}

public sealed record ComponentDecision(
    ComponentState State,
    string Reason,
    string ObservedVersion,
    string RequiredVersion,
    DateTimeOffset CheckedAt,
    bool CanRun);

public sealed record CompatibilityDecision(
    ComponentDecision Gw2Build,
    ComponentDecision OfficialArcDps,
    ComponentDecision Extension,
    ComponentDecision CompanionProtocol,
    ComponentDecision MumbleLink,
    ComponentDecision ApiCache,
    ComponentDecision RecognitionData,
    ComponentDecision ReportSchema)
{
    public bool CanRunCombat =>
        IsRunnable(Gw2Build) &&
        IsRunnable(OfficialArcDps) &&
        IsRunnable(Extension) &&
        IsRunnable(CompanionProtocol);

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, ComponentDecision> Components =>
        new Dictionary<string, ComponentDecision>(StringComparer.Ordinal)
        {
            ["GW2 build"] = Gw2Build,
            ["official arcDPS"] = OfficialArcDps,
            ["owned extension"] = Extension,
            ["companion protocol"] = CompanionProtocol,
            ["MumbleLink parser"] = MumbleLink,
            ["API/cache schema"] = ApiCache,
            ["recognition data"] = RecognitionData,
            ["report schema"] = ReportSchema
        };

    public static CompatibilityDecision ForUnknownBuild(
        long observedBuild,
        DateTimeOffset? checkedAt = null)
    {
        DateTimeOffset observedAt = checkedAt ?? DateTimeOffset.UtcNow;
        string observed = observedBuild.ToString(CultureInfo.InvariantCulture);
        const string compatibleBuild = "signed compatible GW2 build";
        const string currentSchema = "current installed schema";

        ComponentDecision PendingCombat(string reason, string requiredVersion) =>
            new(ComponentState.Pending, reason, observed, requiredVersion, observedAt, CanRun: false);

        ComponentDecision Safe(string reason, string requiredVersion) =>
            new(ComponentState.Compatible, reason, observed, requiredVersion, observedAt, CanRun: true);

        return new CompatibilityDecision(
            PendingCombat("GW2 build is not present in a signed compatibility decision.", compatibleBuild),
            PendingCombat("Official arcDPS compatibility has not been confirmed for this GW2 build.", compatibleBuild),
            PendingCombat("Owned combat extension is paused until a signed compatible build is available.", compatibleBuild),
            PendingCombat("Combat protocol is paused with the owned extension.", "protocol 2 on a compatible extension"),
            Safe("MumbleLink is read-only and remains available while combat compatibility is pending.", "supported MumbleLink parser"),
            Safe("ArenaNet API and local cache features remain available while combat is paused.", currentSchema),
            Safe("Signed recognition data remains usable independently of live combat.", "current signed recognition data"),
            Safe("Previously saved reports remain readable while live combat is paused.", "current report schema"));
    }

    /// <summary>
    /// The Citadel plugin ships inside the app download and only uses the documented
    /// arcDPS extension API, so live combat no longer waits for the retired signed
    /// compatibility feed. The protocol handshake still rejects a mismatched plugin.
    /// </summary>
    public static CompatibilityDecision ForBuiltInPlugin(DateTimeOffset? checkedAt = null)
    {
        DateTimeOffset at = checkedAt ?? DateTimeOffset.UtcNow;
        ComponentDecision Ready(string reason, string requiredVersion) =>
            new(ComponentState.Compatible, reason, "built in", requiredVersion, at, CanRun: true);

        return new CompatibilityDecision(
            Ready("arcDPS keeps itself compatible with the current GW2 build.", "any build arcDPS supports"),
            Ready("Official arcDPS is used through its documented extension API.", "official arcDPS"),
            Ready("The Citadel plugin ships with this app version.", "plugin from this app's download"),
            Ready("The plugin handshake checks the combat protocol version.", "protocol 2"),
            Ready("MumbleLink is read-only.", "supported MumbleLink parser"),
            Ready("ArenaNet API and local cache features are available.", "current installed schema"),
            Ready("Recognition data is bundled with the app.", "bundled recognition data"),
            Ready("Saved reports use the current schema.", "current report schema"));
    }

    private static bool IsRunnable(ComponentDecision component) =>
        component.State == ComponentState.Compatible && component.CanRun;
}
