# Task 3 report: native event conversion and shared encounter semantics

## Scope delivered

- Added a fixed-size, pointer-free native event payload for agent, documented damage, boon, and encounter-context records. Native healing remains unavailable because the documented EVTC callback does not identify it.
- Preserved source and target agent IDs, names, profession, elite specialization, team, instance ID, master instance ID, self evidence, skill ID/name, amount, boon duration, raw state change, provider time, and documented barrier-damage evidence.
- Routed the existing callback sink through the converter without moving conversion outside the callback-entry/unload drain introduced by Task 2.
- Added managed `StateChange` evidence to `NormalizedCombatEvent`.
- Routed normalized reset records through the existing `EncounterState.Reset` method so combat, healing, boons, NPC/siege rows, identity observations, and encounter clocks clear together.
- Updated the native build script so both lifecycle and conversion tests are built before CTest runs.

## Safety and callback boundary

- The converter uses only the documented arcDPS `combat` callback, `cbtevent`, and `ag` fields.
- Supported state changes are explicit: combat, enter combat, exit combat, and buff apply. Unsupported state changes and activation/zero-amount records are rejected.
- Negative `value` and negative `buff_dmg` records are rejected. They are not treated as healing, and neither a skill ID nor a skill name can manufacture healing.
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

- Verification is local and synthetic; live in-game combat/boon reception and confirmation that native healing remains unavailable are explicit later release gates.
- The native queue is still an in-process bounded shell. Task 4 owns serialization and secure per-user transport to the companion.

## Fix round 1: documented callback semantics and auditable identity evidence

### Findings addressed

- Removed `ConvertedEventKind::Healing` and the synthetic negative-value healing convention. Both negative direct `value` and negative `buff_dmg` records now produce no converted event.
- Added explicit `AgentChangeKind` values for documented agent additions, removals, and target changes. Addition records preserve the account name and subgroup from `dst`; removal and target-change callbacks no longer masquerade as additions.
- Enter/exit context records now store `dst_agent` as `context_subgroup`, `value` as source profession, and `buff_dmg` as source elite specialization. They do not create a target actor from the overloaded `dst_agent` field.
- Split actor identity evidence into `event_agent` and `callback_agent`, retaining mismatches and partial evidence for later managed resolution rather than merging the two IDs.
- Added focused cases for all three agent callback forms, enter/exit overloads, mismatched raw/callback IDs, and negative direct/buff rejection.

### TDD evidence

1. Replaced the manufactured healing test with direct and buff negative-record rejection. `powershell -File scripts\Build-ArcExtension.ps1 -TestOnly` failed with `Negative callback amounts must remain unsupported rather than inferred as healing.` while the old conversion remained.
2. Removed the healing kind and negative-value conversion; the same focused command then passed 2/2 native tests.
3. Added the agent classification, context-overload, and mismatched-ID cases against the old payload API. The focused build failed with missing `AgentChangeKind`, `event_agent`, `callback_agent`, `account_name`, `subgroup`, and `context_subgroup` members before implementation.
4. Added the minimum payload fields and explicit mappings; the focused command then passed both the converter and unchanged lifecycle suites.

### Exact final verification

- Command: `powershell -File scripts\Build-ArcExtension.ps1 -Configuration Release`
  - Output: `extension_lifecycle_tests` passed; `event_converter_tests` passed; `100% tests passed, 0 tests failed out of 2`; `Built AMD64 extension: C:\.gw2citadel-build\arc-extension\Release\arcdps_gw2citadel.dll`.
- Command: `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics" --no-restore`
  - Output: `Passed! - Failed: 0, Passed: 50, Skipped: 0, Total: 50`.

## Fix round 2: context records have no target actor

- Strengthened the enter/exit test with a non-null callback target plus nonzero `dst_instid` and `dst_master_instid` values. It checks every `ActorEvidence` target field: event/callback IDs, profession, elite, team, subgroup, instance, master instance, self, name, and account name.
- Red command: `powershell -File scripts\Build-ArcExtension.ps1 -TestOnly`.
  - Output: lifecycle passed, converter failed with `Enter/exit context must preserve subgroup, profession, and elite overloads.`
- Removed target construction from `MakeContext`; enter/exit records now leave the entire target payload default-initialized even when arcDPS supplies misleading callback target metadata or nonzero destination instance fields.
- Final command: `powershell -File scripts\Build-ArcExtension.ps1 -Configuration Release`.
  - Output: `extension_lifecycle_tests` passed; `event_converter_tests` passed; `100% tests passed, 0 tests failed out of 2`; `Built AMD64 extension: C:\.gw2citadel-build\arc-extension\Release\arcdps_gw2citadel.dll`.
- Final command: `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics" --no-restore`.
  - Output: `Passed! - Failed: 0, Passed: 50, Skipped: 0, Total: 50`.
