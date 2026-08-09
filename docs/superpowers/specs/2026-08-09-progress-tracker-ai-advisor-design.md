# Progress Tracker and Optional AI Advisor Design

## Goal

Track supported daily, weekly, character, and account progress using documented GW2 API data, then optionally explain factual findings through an OpenAI-powered advisor.

## Tracker Coverage

`DAILY` is an independent master trigger. The tracker covers supported Wizard's Vault daily and weekly objectives, daily fractals, daily raid bounties, expansion and Living World daily rotations, dungeon progress, world-boss completion, weekly raid encounters, story and quest progress, training, and other documented account progression.

The selected character is matched from documented Mumble identity data to `/v2/characters`. Character analysis may include core metadata, active build and equipment tabs, specializations, traits, skills, equipment, attributes, upgrades, infusions, training, quests, recipes, and supported hero-point data.

## Accuracy Rules

- Public schedules and private account completion are displayed separately.
- Every result shows its API endpoint category and last refresh time.
- The client validates required key permissions before requesting a private endpoint.
- Unsupported, empty, delayed, or known-broken responses display `Data unavailable`.
- The currently documented hero-point endpoint limitation means the client may report incomplete training and show official challenge locations, but it does not name a specific missing challenge without reliable completion data.
- Deterministic local rules produce factual findings before any AI request.

## Optional OpenAI Advisor

`AI ADVISOR` is an independent master trigger and is off until configured. Users supply their own OpenAI API key and acknowledge that API usage may incur charges. The key is stored in Windows Credential Manager and is never written to settings, logs, reports, Discord, prompts, or release packages.

Before sending, the interface previews a minimized, structured summary containing only the selected character facts and tracker findings needed for the question. It never sends GW2 or OpenAI keys, raw inventories, account identifiers, chat, combat logs, webhook URLs, or unrelated personal information. Users can cancel or edit the summary.

The advisor can explain missing training, equipment gaps, daily or weekly priorities, encounter preparation, and suggested next steps. It clearly labels generated advice and cannot alter the game, account, build, equipment, or files.

GW2Citadel remains fully functional without OpenAI. Local factual findings are authoritative over generated prose when the two disagree.

## Refresh and Performance

Public metadata uses a bounded cache. Private progress refreshes on demand and at a conservative interval while its panel is visible. AI requests occur only after explicit user action. No account or AI work runs during combat unless the user opens the relevant panel.

## Verification

Tests cover API permission validation, character matching, daily and weekly reset boundaries, raid completion comparison, unavailable hero-point data, local finding precedence, redaction, consent, key-storage boundaries, AI-disabled operation, request cancellation, and cache behavior.
