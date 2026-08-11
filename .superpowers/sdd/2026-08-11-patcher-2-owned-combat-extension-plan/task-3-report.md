# Task 3 report: native event conversion and shared encounter semantics

## Scope delivered

- Added a fixed-size, pointer-free native event payload for agent, damage, healing, boon, and encounter-context records.
- Preserved source and target agent IDs, names, profession, elite specialization, team, instance ID, master instance ID, self evidence, skill ID/name, amount, boon duration, raw state change, provider time, and documented barrier-damage evidence.
- Routed the existing callback sink through the converter without moving conversion outside the callback-entry/unload drain introduced by Task 2.
- Added managed `StateChange` evidence to `NormalizedCombatEvent`.
- Routed normalized reset records through the existing `EncounterState.Reset` method so combat, healing, boons, NPC/siege rows, identity observations, and encounter clocks clear together.
- Updated the native build script so both lifecycle and conversion tests are built before CTest runs.

## Safety and callback boundary

- The converter uses only the documented arcDPS `combat` callback, `cbtevent`, and `ag` fields.
- Supported state changes are explicit: combat, enter combat, exit combat, and buff apply. Unsupported state changes and activation/zero-amount records are rejected.
- Healing classification comes from a negative callback amount, never from a skill ID or skill name. Positive values remain damage even when the skill name sounds like healing.
- Boon recipient and duration come directly from the documented buff-apply callback fields.
- `overstack_value` is retained as barrier damage; the converter does not guess barrier generation or healing from it.
- No memory scanning, private hooks, input automation, packet modification, or ArenaNet-file patching was added.

## TDD evidence

1. Added native conversion and managed reset-event tests before implementation.
2. Native red run failed because `event_converter.h` did not exist.
3. Managed red run failed because the Reset record left the combat table populated.
4. Implemented the converter, sink integration, raw evidence payload, and shared reset branch.
5. The first combined lifecycle run identified that the existing lifecycle fixture used a zero-value event. The converter correctly rejected it before its pause point; changing that fixture to one point of damage restored its intended lifecycle-only meaning.

## Verification

- `powershell -File scripts\Build-ArcExtension.ps1 -Configuration Release`: 2/2 native tests passed; AMD64 DLL built successfully.
- `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics" --no-restore`: 50 passed, 0 failed, 0 skipped.
- `dumpbin /exports`: exactly `get_init_addr` and `get_release_addr` remain exported.
- `git diff --check`: no whitespace errors.

## Self-review

- Confirmed callback admission still occurs before conversion and release still waits for all admitted and rejected callbacks to exit.
- Confirmed event payload strings are copied into bounded arrays and do not retain arcDPS callback pointers.
- Confirmed source/target IDs use the event fields while profession/team/instance/master-instance evidence remains raw for the managed identity resolver.
- Confirmed a known skill ID/name cannot independently create healing.
- Confirmed all reset entry points converge on `EncounterState.Reset`.

## Concerns

- Verification is local and synthetic; live in-game combat/healing/boon reception remains an explicit later release gate.
- The native queue is still an in-process bounded shell. Task 4 owns serialization and secure per-user transport to the companion.
