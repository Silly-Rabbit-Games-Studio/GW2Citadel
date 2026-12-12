# GW2Citadel Combat Normalizer, Column Detail, and Real Time Design

## Purpose

GW2Citadel will add an original normalization layer between supported Guild Wars 2 data providers and the statistics interface. The first release stabilizes the ArcDPS meter, replaces the binary column toggle with a persistent three-level slider, and adds a final REAL TIME tab. Nexus is not required and no Nexus implementation, assets, or proprietary code will be copied.

## Supported Data Boundary

The feature may consume only data delivered through the existing ArcDPS bridge, the optional healing provider, MumbleLink, and official Guild Wars 2 web APIs. It must not scan arbitrary game memory, automate input, reveal hidden enemies, infer private squad information, or claim unavailable data is live.

Every normalized record includes its source and receipt time. Missing or malformed fields produce explicit unknown values or a diagnostic event; they must not create fabricated player names, professions, teams, targets, healing, or boon values.

## Architecture

The existing `ArcBridgeClient` remains responsible only for pipe connection, subscription, reconnect, shutdown, and delivery of raw provider messages. A new provider-independent combat normalizer parses supported raw messages into typed records. An encounter state component consumes those records and owns accumulated combat, healing, boon, NPC, siege, party, and squad state. `StatisticsWindow` renders immutable snapshots rather than parsing provider JSON itself.

This separation keeps the game-facing bridge small, makes malformed input testable, and allows future providers to produce the same typed records without changing table calculations.

## Normalized Records

The first provider supports these record categories:

- Connection state: provider connected, disconnected, rejected, stale, or closing.
- Agent identity: stable provider identifier, displayed name, profession, elite specialization, team, self status, and known friendly/enemy relationship.
- Group membership: party or squad join, update, subgroup/role change, and leave when supplied by the provider.
- Damage: source, target, skill identifier, direct or condition damage, amount, and provider timestamp.
- Healing: source, recipient, skill/effect, amount, and provider timestamp when supplied by the healing provider or supported ArcDPS event.
- Boon: source, recipient, boon identifier, applied duration, removed duration when available, and provider timestamp.
- NPC or siege participation: supported target identity, classification, and accumulated damage taken.
- Context: local player, map, Commander status, and WvW team/objective updates when supplied by MumbleLink or the official API.

Unknown agents remain `Unknown`, `Ally`, `Enemy`, or `NPC/Creature` according to evidence actually present in the event. Enemy character names are not exposed where the game/provider withholds them. Owned pets and summons retain their own row and identify the owning profession when available.

## Encounter Behavior

One encounter clock drives Combat, Healing, Boons, NPCs, and Siege. Supported activity updates the encounter timestamp. Manual reset and the existing one-to-thirty-minute inactivity reset clear all accumulated encounter tables together but do not clear the Real Time diagnostic history.

DPS and HPS use the normalized encounter duration with a one-second minimum denominator. Invalid negative values, state-change events, activation-only events, and unsupported messages do not add damage or healing. Reconnects must not duplicate subscriptions or replay previously processed records.

## Column Detail Slider

The context-menu action `SHOW ALL COLUMNS` is replaced with `COLUMN DETAIL`. Its submenu contains a horizontal three-position slider with the labels `ESSENTIAL`, `STANDARD`, and `DETAILED`. The selected value is stored in `CitadelSettings` and restored at startup.

Column levels affect presentation only; changing the slider never clears or recalculates encounter data.

- Essential shows compact primary values suitable for the smallest overlay.
- Standard adds target and the most useful encounter values.
- Detailed exposes every supported column and permits horizontal scrolling.

The initial visibility matrix is:

| Tab | Essential | Standard additions | Detailed additions |
| --- | --- | --- | --- |
| Combat | Player, Profession, Damage, DPS | Target | Provider identifiers and supported skill/event details |
| Healing | Player, Healing, HPS | Recipient/Target, Profession | Healing skill/effect, revives, and source details |
| Boons | Player, Quickness, Alacrity, Might | Profession, Protection, Fury, Regeneration | Resolution, Vigor, Stability, Aegis, Swiftness, Resistance |
| NPCs | NPC, Type, Damage taken | Target/owner relationship | Supported identifiers and source details |
| Siege | WvW weapon, Type, Damage taken | Target/owner relationship | Supported identifiers and source details |

The overlay may widen within the available work area for Standard and Detailed modes, but it must remain draggable, resizable, minimizable, and recoverable on the current monitor.

## Real Time Tab

`REAL TIME` is appended after `SIEGE`. It displays a chronological, timestamped feed of normalized supported events and provider health. Each row contains Time, Source, Category, Actor, Target, Summary, and Status. Column Detail applies to this tab as follows: Essential shows Time, Category, and Summary; Standard adds Source, Actor, and Target; Detailed adds Status and supported identifiers.

The feed accepts combat, healing, boon, target, party/squad, map, Commander, WvW objective, connection, rejection, parse-error, reset, and stale-provider events. It is a diagnostic and transparency surface, not a combat log replacement.

The in-memory feed is bounded to the newest 500 rows. UI refreshes are batched no faster than the existing 500-millisecond statistics refresh. A `CLEAR FEED` action clears only Real Time rows. Encounter reset adds a reset entry instead of erasing the feed.

## Failure Handling

- A malformed provider event is rejected without terminating the pipe loop or UI thread.
- Repeated equivalent connection states are coalesced.
- Provider disconnect marks its state unavailable while preserving the current tables until manual or timed encounter reset.
- UI updates occur on the dispatcher through immutable snapshots.
- Closing GW2, the bridge, or Citadel cancels background work within the existing bounded shutdown window.
- Unsupported data is labeled unavailable; the application never substitutes live-looking placeholder values.

## Security and Licensing

The implementation is written from this specification and public provider contracts. Nexus is optional and no Nexus source or assets are incorporated. Third-party binaries are not downloaded or replaced by this feature. API keys remain in Windows Credential Manager. Local pipe input is treated as untrusted and validated before use.

## Verification

Automated tests must prove:

- representative legacy and current bridge messages normalize into the expected typed records;
- malformed, negative, activation-only, and state-change events cannot inflate statistics;
- friendly, enemy, NPC, pet, summon, profession, and target labels follow evidence from provider events;
- damage, healing, boon uptime, DPS, HPS, and shared reset timing are deterministic;
- the slider persists all three values and applies the exact visibility matrix without deleting data;
- Real Time ordering, source labels, coalescing, 500-row bound, clearing, and reset entries work;
- missing, rejected, healthy, closing, and reconnecting bridge lifecycles remain bounded;
- existing map, marker, updater, packaging, and shutdown tests remain green.

Manual preview verification covers dragging, resizing, minimizing, switching all tabs and slider levels, bridge loss/recovery, encounter reset, and normal GW2/Citadel shutdown. Live-game results remain explicitly unverified until those checks are performed with Guild Wars 2 running.
