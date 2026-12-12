# GW2Citadel Patcher 2 and Owned Combat Extension Design

Date: 2026-08-11  
Status: Approved architecture; implementation pending

## Goal

Reduce the live GW2 installation to one official arcDPS loader and one original
GW2Citadel extension, while keeping the overlay in a separate original companion
application. Major Guild Wars 2 updates must fail safely instead of crashing the
game or silently loading incompatible combat providers.

## Installed components

1. `d3d11.dll` remains the unmodified official arcDPS loader. It is obtained only
   from DeltaConnected and is never represented as GW2Citadel code.
2. `arcdps_gw2citadel.dll` is the original GW2Citadel arcDPS extension. It owns
   combat, healing, boon, profession, target, NPC, siege, encounter-reset, and
   sanitized event-export logic.
3. `GW2Citadel.exe` is the original out-of-process companion. It owns the overlay,
   maps, MumbleLink, ArenaNet API features, Discord reports, settings, diagnostics,
   update UI, and recovery workflow.

The core installation no longer requires `arcdps_bridge.dll`,
`arcdps_healing_stats.dll`, `d3d9_arcdps_table.dll`, or
`arcdps_unofficial_extras.dll`. Features unique to those projects are not copied.

The add-on setup screen therefore shows only two required providers:

- `Official arcDPS` with its independent compatibility and update state;
- `GW2Citadel Extension` covering the former bridge, healing, boon, and Citadel
  combat-provider roles.

Optional integrations appear in a separate section and are never presented as
required GW2Citadel components.

## Existing-install migration

Patcher 2 detects the old bridge, Healing Stats, Boon Table, and Unofficial Extras
files but does not alter them while Guild Wars 2 is running. After the game and
all related processes close, `Simplify installation` performs a previewed,
transactional migration:

1. Verify that the new GW2Citadel extension and companion package are authentic.
2. Back up the old provider files and their configuration into a dated migration
   folder outside the active add-on directory.
3. Install the verified GW2Citadel extension.
4. Run startup and protocol validation.
5. Disable the superseded providers only after validation succeeds.
6. Restore the complete prior layout automatically if validation fails.

The migration does not merge third-party binaries into a new file. It replaces
their required roles with original GW2Citadel implementations, which keeps
ownership, licensing, compatibility, and rollback boundaries clear.

## Technical and safety boundary

The GW2Citadel extension consumes only documented arcDPS extension callbacks. It
does not scan Guild Wars 2 memory, inject private hooks, automate player input,
modify packets, patch ArenaNet binaries, or reproduce proprietary third-party
code. ArenaNet API and MumbleLink data remain read-only.

The companion remains out of process so an overlay failure cannot directly bring
down Guild Wars 2. The extension exports a small versioned local protocol with
bounded messages, explicit lengths, validation, and reconnect behavior. No API
keys or Discord webhook secrets cross the combat event channel.

## Combat ownership

`arcdps_gw2citadel.dll` normalizes arcDPS events into stable GW2Citadel records.
It calculates and labels:

- direct and condition damage, encounter damage, DPS, and breakbar contribution;
- healing and barrier totals plus HPS when the callback contains supported data;
- boon generation, recipient attribution, and encounter uptime;
- player, target, profession or specialization, friendly/enemy classification;
- pets and summons as NPC pet/summon records without inventing player ownership;
- NPC and siege activity when supported by received combat agents and events;
- one shared encounter reset applied to combat, healing, and boons.

Unavailable callback data is displayed as unavailable, never guessed from the
public API or MumbleLink.

## Patcher 2 trust model

GW2Citadel-owned releases use an HTTPS, fixed-origin, cryptographically signed
manifest with exact SHA-256 hashes, sizes, versions, and compatibility metadata.
Downloads are staged privately, verified before use, and installed transactionally
with durable backup and rollback records.

Official arcDPS is a separately managed provider:

- it is checked only against DeltaConnected's official endpoint;
- a changed upstream MD5 or version is detection evidence, not installation
  authorization by itself;
- the user must press `Install verified arcDPS update` before replacement;
- it is never bundled, renamed, modified, or uploaded as a GW2Citadel asset.

No DLL or executable is replaced while Guild Wars 2, GW2Citadel, or a relevant
launcher/child process is active. The updater refuses ambiguous installation
paths and never writes to ArenaNet-owned files other than placing the separately
approved official arcDPS loader at its documented location.

## Major GW2 update behavior

On startup and every 20 minutes while the updater service is active, Patcher 2
checks the current GW2 build and the last known compatibility decision. A new or
unknown build produces this fail-closed sequence:

1. Mark live combat as `Compatibility pending`.
2. Prevent the GW2Citadel combat extension from loading on the next safe launch,
   without deleting it.
3. Preserve maps, API, MumbleLink, settings, and previously saved reports where
   those features remain compatible.
4. Notify the user: `GW2 update detected - combat temporarily paused; maps and
   API remain available.`
5. Check for a verified official arcDPS update and a compatible signed
   GW2Citadel extension release.
6. Stage updates, but install only after all relevant processes close.
7. Re-enable combat only after the complete compatibility gate passes.

The updater cannot promise immediate compatibility when arcDPS itself has not yet
been updated by its owner.

## Compatibility gate

The gate records separate states for the GW2 build, official arcDPS loader,
GW2Citadel extension, companion protocol, MumbleLink parser, API/cache schema,
recognition data, and report schema. Each component is `compatible`, `pending`,
or `blocked`, with a plain-language reason. A later periodic check must not erase
an already staged provider plan.

## Recovery and notifications

Patcher 2 provides:

- dated backups of every file it replaces;
- crash-safe install journals and atomic same-volume replacement;
- automatic rollback when startup validation fails;
- `Repair GW2Citadel` for owned files only;
- `Restore previous arcDPS` only from a verified local backup and with explicit
  user confirmation;
- notifications for update detected, download verified, waiting for game exit,
  compatibility pending, installation complete, rollback complete, and action
  required;
- a diagnostic export that excludes API keys, webhook URLs, account identifiers,
  and private combat/player data by default.

## Resource use

The extension performs bounded aggregation and sends batched deltas instead of
rendering UI in the game process. The companion reduces refresh work when hidden
or minimized, pauses expensive map redraws when unchanged, and uses a single
20-minute update scheduler. Combining unrelated DLL files is not treated as a
CPU or memory optimization.

## Testing and release gates

Before a preview is published:

- unit tests cover damage/healing/boon aggregation, identity classification,
  reset behavior, malformed callbacks, and reconnects;
- protocol tests cover version mismatch, oversized input, disconnect, and clean
  shutdown;
- updater tests cover signature/hash failure, interrupted installs, rollback,
  process races, staged-plan preservation, and unknown GW2 builds;
- an extracted release is tested for startup, normal close, game exit, minimize,
  map change, and an incompatible-build simulation;
- live in-game validation is explicitly reported as tested or untested rather
  than inferred from local simulations.

## Non-goals

- Reimplementing arcDPS's private game hooks.
- Copying or repackaging third-party extension code as GW2Citadel.
- Guaranteeing uninterrupted combat data immediately after every GW2 update.
- Modifying Guild Wars 2 gameplay, input, networking, or anti-cheat behavior.
