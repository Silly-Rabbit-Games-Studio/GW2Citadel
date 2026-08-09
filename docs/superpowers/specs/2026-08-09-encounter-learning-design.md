# Encounter Learning Design

## Goal

Provide optional, factual encounter learning for five-player parties, ten-player squads, and supported public instances while never automating controls or claiming hidden game state.

## Coverage

The catalog supports story encounters, dungeons, Fractals of the Mists, Dragon Response Missions, raid wings, strike and other supported public instances, expansion encounters, and Living World encounters. Each guide records group size, prerequisites, phases, mechanics, positioning, roles, crowd control, breakbars, defensive responses, dodge guidance, failure conditions, and source attribution.

## Activation

- `LEARNING` is a master on/off trigger.
- Automatic selection uses supported arcDPS encounter identifiers and documented current-map context.
- A manual browser selects category, instance, wing, encounter, and difficulty.
- Manual selection always remains available when automatic identification is absent or ambiguous.
- The selected guide is cached locally and does not require an AI service.

## Combat Assistance Boundary

Learning mode may display instructions such as `Prepare to dodge`, `Move behind the boss`, or `Break the defiance bar`. It never presses dodge, moves the character, selects targets, reads undocumented memory, inspects packets, or reveals hidden actors. Timing cues are derived only from supported encounter events, published schedules, or user-selected practice sequences.

## Character Context

When a GW2 API key grants the required permissions, the guide may adapt explanations to the selected character's profession, active build, equipment metadata, and training. API metadata is labeled with its refresh time and is not treated as second-by-second combat state.

## Interface

The minimap shows only a short next-mechanic card. A separate compact learning panel contains the complete phase list, practice mode, glossary, and source links. Visual alerts are enabled with the feature; optional sound is disabled by default.

## Verification

Tests cover automatic/manual selection precedence, unknown encounters, feature toggles, mechanic ordering, disabled sound, stale API labels, guide caching, and the absence of input automation paths.
