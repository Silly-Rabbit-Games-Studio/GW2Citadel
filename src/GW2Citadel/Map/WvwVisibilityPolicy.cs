namespace GW2Citadel.Map;

public enum WvwRevealSource
{
    None,
    Watchtower,
    Sentry,
    MistSentryTurret,
    TargetPainterTrap
}

public static class WvwVisibilityPolicy
{
    public static bool CanShowEnemy(WvwRevealSource source, bool viewerOwnsSource, bool hasDocumentedPosition) =>
        hasDocumentedPosition && viewerOwnsSource && source is
            WvwRevealSource.Watchtower or
            WvwRevealSource.Sentry or
            WvwRevealSource.MistSentryTurret or
            WvwRevealSource.TargetPainterTrap;
}
