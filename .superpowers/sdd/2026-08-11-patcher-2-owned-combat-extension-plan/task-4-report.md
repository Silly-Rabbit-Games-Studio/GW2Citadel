# Task 4 report: secure per-user pipe server and companion client

## Scope delivered

- Added the owned message-mode pipe at `GW2Citadel.Combat.v2.<WindowsSessionId>` and a matching companion client default.
- Restricted both the pipe DACL and the 32-byte startup nonce file to the current Windows user and SYSTEM with protected ACLs; remote pipe clients are rejected.
- Kept the GWC2 protocol-v2 header and 65,536-byte frame maximum from Task 1. The client reports protocol mismatch separately from missing, rejected, disconnected, cancelled, and normal-close outcomes.
- Added a bounded, nonblocking native event queue and explicit little-endian event payload that retains Task 3 source/target event IDs, callback IDs, names, account evidence, profession, elite, team, subgroup, instance/master instance, self evidence, context, agent change, skill, amount, duration, barrier damage, state change, and provider time.
- Integrated the pipe worker behind the Task 2 callback admission/drain boundary. Shutdown closes/cancels the owned pipe before joining, does not wait indefinitely for a client that stops reading, and does not accept events after `Stop()` returns.
- Added sequential reconnect support without replaying the disconnected session queue. A second server for the same session is rejected before it can replace the active nonce.
- Kept `ArcBridgeClient` as a documented migration diagnostic; Task 5 still owns removing it from normal application startup.

## TDD evidence

1. Added managed real-pipe lifecycle tests and the native server test harness before either implementation existed.
2. Managed red run failed with missing `CitadelCombatClient`, `CombatConnectResult`, and evidence properties. Native red run failed because `pipe_server.cpp` did not exist.
3. Added the minimum client/server, ACL, handshake, event codec, and lifecycle integration to make the missing, rejected, healthy, disconnect, cancellation, and normal-close cases pass.
4. Added a stalled-reader shutdown test; it failed because a synchronous pipe write could retain shutdown. Switched the server to cancellable overlapped I/O with bounded close handling.
5. Added a single-instance/nonce-integrity test; it failed because the second server wrote the nonce before discovering the occupied pipe. The server now claims the first pipe instance before creating its nonce.
6. A repeated native run exposed a close-frame ownership race. Shutdown now claims the active handle before stopping the worker and performs a bounded peer-close wait after `Closing`; the pipe suite then passed 10 consecutive repetitions.
7. Mutation-checked the truncated event header: reverting the 45-byte payload-header guard reproduced an escaping `ArgumentOutOfRangeException`; restoring it returned a rejected result.

## Verification

- `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --filter "CitadelCombatClientTests|ArcBridgeClientLifecycleTests" --no-restore`: 13 passed, 0 failed, 0 skipped.
- `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --no-restore`: 267 passed, 0 failed, 0 skipped.
- `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -Configuration Release`: 3/3 native tests passed and the AMD64 extension built.
- `ctest -R pipe_server_tests --repeat until-fail:10`: 10 consecutive pipe-server test runs passed.
- `dumpbin /exports`: exactly `get_init_addr` and `get_release_addr` remain exported.
- `git diff --check`: no whitespace errors.

## Self-review

- Confirmed the pipe and nonce ACLs contain only current-user and SYSTEM allow entries.
- Confirmed no nonce, API key, webhook, or private combat payload is logged.
- Confirmed malformed, oversized, wrong-protocol, and wrong-nonce inputs fail closed.
- Confirmed native callback entry-to-exit accounting and all existing event-conversion semantics remain under their prior tests.
- Confirmed no stale native queue is replayed after disconnect and no second same-session server can replace the active nonce.

## Concerns

- Verification is local and synthetic. Live arcDPS/Guild Wars 2 event receipt remains a later release gate.
- The existing project nullability warnings remain outside Task 4 and do not fail the build.
