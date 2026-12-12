# GW2Citadel Competitive Map Team Layers Design

## Purpose

Add an original, safe competitive-map layer to GW2Citadel that automatically presents Guild Wars 2 team colors and account-aware context without inferring hidden player positions.

## Mode behavior

GW2Citadel classifies the current map from Mumble Link and verified map metadata.

- WvW uses red, green, and blue teams.
- Structured PvP uses red and blue teams.
- PvE uses friendly, party, squad, commander, mentor, neutral, and objective presentation without competitive team coloring.
- The WvW status panel is automatically visible while on a WvW map and automatically hidden outside WvW. The user may minimize it for the current session.

Mode transitions clear all prior competitive player markers before the new mode renders.

## API enrichment

When the user has connected a Guild Wars 2 API key with the required permissions, Citadel may enrich the overlay with:

- account home world/server name;
- WvW rank when supplied by the account endpoint;
- current WvW match identity and the account world's assigned red, green, or blue side;
- all three WvW teams' scores, victory points, and available skirmish state;
- WvW map and objective ownership for camps, towers, keeps, and castles;
- objective last-flip and guild-owner information when the API supplies it;
- account and PvP information supported by the user's granted permissions.

Public WvW data continues to work without a key where the official API permits it. Account-specific identity fails closed with a clear `API KEY REQUIRED`, `PERMISSION REQUIRED`, `NOT ASSIGNED`, or `API UNAVAILABLE` state. Citadel never guesses the user's team color.

API calls use a bounded background refresh, cancellation, local expiry, and a last-updated label. Expired data is visibly stale and cannot authorize live player-marker presentation.

## Live marker sources

The official API does not serve as a source of live squad, friendly, or enemy coordinates. Live competitive player markers are created only from icons visibly rendered inside the verified Guild Wars 2 minimap or expanded map crop.

Supported visual classes are:

- visible blue/cyan and green party or squad dots;
- visible commander and mentor tags;
- visible red, green, and blue competitive player dots where the current mode supports those teams;
- visible red/orange WvW enemy dots produced by a legitimate in-game reveal such as a Sentry, Watchtower, Mist Sentry Turret, Target Painter Trap, or other documented visible reveal.

An overhead chevron or nameplate outside the map crop is not converted into a map position.

## Privacy and competitive safety

Citadel mirrors only what the local Guild Wars 2 client visibly renders. It does not read game memory, inspect packets, automate gameplay, calculate hidden positions, or preserve a revealed enemy after the source icon disappears.

Every live marker is cleared when any of the following occurs:

- the icon is absent for the confirmation/expiry window;
- capture pauses, fails, or becomes stale;
- Guild Wars 2 is minimized or exits;
- the map, shard, instance, or game mode changes;
- calibration becomes invalid.

Enemy markers are never reconstructed from combat events, target selection, movement prediction, objective routes, or API data. Stealthed targets remain hidden unless Guild Wars 2 itself visibly renders an allowed map marker.

## WvW presentation

The always-on WvW panel shows red, green, and blue together. It includes the account world/server, WvW rank, current match/map, assigned side, scores, victory points, and available skirmish details. The assigned team is highlighted without suppressing the other two.

Objective icons and territory borders use official WvW ownership data. Live player dots use only the visual-marker pipeline. Each layer has an independent toggle:

- team scores;
- objective ownership and borders;
- party and squad members;
- commander and mentor tags;
- visibly revealed enemies.

## PvP presentation

Structured PvP switches to a red-versus-blue legend. It does not display WvW territory, objectives, skirmishes, or three-team scores. API data may enrich supported account and PvP information, but it does not create live player positions.

## Calibration and recognition

Minimap and expanded-map layouts have separate verified calibration profiles. Recognition separates color classification from silhouette classification so a red objective icon cannot become an enemy-player dot and a blue objective cannot become a squad member.

Candidate markers require consecutive-frame confirmation. Team assignment uses the current competitive-mode palette and never re-labels an unknown color as the user's team. Low-confidence candidates are omitted.

## Failure handling

The UI reports API and visual-capture states independently. Examples include `WVW API READY`, `WVW API STALE`, `VISIBLE MARKERS CALIBRATING`, and `VISIBLE MARKERS UNAVAILABLE`. Losing either source does not fabricate data from the other.

The last valid objective snapshot may remain visible with a stale timestamp for a short bounded interval. Live player markers clear immediately on capture invalidation and are never retained as stale markers.

## Testing

Automated tests cover:

- WvW three-team and PvP two-team mode selection;
- account world-to-match-side resolution without a hardcoded green side;
- API permission, unavailable, stale, and not-assigned states;
- red, green, blue, squad, commander, mentor, objective, and revealed-enemy classification;
- rejection of wrong silhouettes and objective/player confusion;
- two-frame confirmation and disappearance expiry;
- minimap versus expanded-map calibration;
- map, shard, instance, mode, minimize, and exit clearing;
- layer-toggle persistence.

Manual in-game verification remains required for real WvW/PvP colors, squad dots, expanded-map geometry, reveal expiry, API assignment, transitions, and normal shutdown. Automated fixtures cannot be described as live-game verification.

## Release boundary

The feature ships as a new Windows preview after automated verification and manual testing instructions are complete. It remains opt-in for visible competitive player markers. No Nexus binary is bundled or required, and no third-party code is copied into Citadel.
