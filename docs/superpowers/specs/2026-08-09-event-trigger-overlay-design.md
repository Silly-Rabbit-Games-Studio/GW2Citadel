# Event Trigger Overlay Design

## Goal

Add optional event selection, map markers, countdowns, and reminders to the native GW2Citadel minimap without using a website or claiming instance-specific live state that documented providers do not expose.

## Controls

- `EVENTS` is a master on/off trigger.
- Its selector contains `Current Map`, `Starting Soon`, and `All` filters.
- Categories include current-map scheduled events, world bosses, and major expansion or Living World metas.
- Every event may be selected independently.
- Visual reminders are enabled with the feature. Sound is optional and disabled by default.
- Reminder intervals are selectable from 5, 10, 15, or 30 minutes before the scheduled start.

## Event State

Each event has a stable ID, name, category, map ID, map position when verified, UTC schedule, expected duration, source label, and limitations. The overlay displays `Upcoming`, `Starting`, `Scheduled Window`, or `Schedule Unavailable`. It uses `Active` only when a documented provider supplies live state for the current instance.

Guild-triggerable, manually triggered, or instance-dependent encounters carry an explicit warning. Missing data never becomes a fabricated countdown.

## Integration

The minimap renders selected verified locations and a compact countdown list. Map changes update the Current Map filter without clearing the user's selections. Event work pauses while the feature or minimap is off.

## Sources and Updates

Official GW2 API metadata and published synchronized schedules are the primary sources. Schedule data ships as a signed, versioned GW2Citadel catalog that can be updated independently after review. The application does not scrape arbitrary websites at runtime.

## Verification

Tests cover recurrence calculations, UTC boundaries, filters, selection persistence, sound default-off behavior, map changes, manually triggered warnings, unsupported schedules, and suppression while disabled.
