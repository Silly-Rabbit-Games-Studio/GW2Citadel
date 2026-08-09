namespace GW2Citadel.Map;

public enum WvwRevealSource
{
    None,
    Watchtower,
    Sentry,
    MistSentryTurret,
    TargetPainterTrap,
    Sniff
}

public static class WvwVisibilityPolicy
{
    public static bool CanShowEnemy(WvwRevealSource source, bool viewerOwnsSource, bool hasDocumentedPosition, bool targetIsStealthed = false) =>
        hasDocumentedPosition && viewerOwnsSource && !(source == WvwRevealSource.Sniff && targetIsStealthed) && source is
            WvwRevealSource.Watchtower or
            WvwRevealSource.Sentry or
            WvwRevealSource.MistSentryTurret or
            WvwRevealSource.TargetPainterTrap or
            WvwRevealSource.Sniff;
}
