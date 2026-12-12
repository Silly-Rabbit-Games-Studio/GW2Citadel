# Task 4 report: secure per-user pipe server and companion client

## Scope delivered

- Added the owned message-mode pipe at `GW2Citadel.Combat.v2.<WindowsSessionId>` and a matching companion client default.
- Restricted both the pipe DACL and the 32-byte startup nonce file to the current Windows user and SYSTEM with protected ACLs; remote pipe clients are rejected.
- Kept the GWC2 protocol-v2 header and 65,536-byte frame maximum from Task 1. The client reports protocol mismatch separately from missing, rejected, disconnected, cancelled, and normal-close outcomes.
- Added a bounded, nonblocking native event queue and explicit little-endian event payload that retains Task 3 source/target event IDs, callback IDs, character display names, profession, elite, team, subgroup, instance/master instance, self evidence, context, agent change, skill, amount, duration, barrier damage, state change, and provider time. ArenaNet account names are deliberately serialized as empty strings.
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

## Round 1 hardening

### Red evidence

- Callback admission regression failed with `Callbacks must not increment after release observes terminal zero.` The prior entry lock could be released before shutdown's final zero observation, allowing a late callback to increment afterward.
- Pending-connect regression failed with `Stop must await terminal ConnectNamedPipe cancellation before event teardown.` The worker could leave a pending overlapped connect without proving terminal completion first.
- Real reconnect regression failed with `Disconnected-session events must not replay after reconnect.` Events were accepted while no authenticated client owned the session.
- Managed concurrency regression expected connection transitions `[true]` but observed `[true,false]` when already-cancelled attempts ran beside an active connection.
- Native privacy regression failed with `account name crossed the pipe` when an ArenaNet account name was present in source evidence.

### Fixes

- Replaced the callback entry lock plus separate count with one lock-free atomic admission state: its closed high bit and in-flight count are changed atomically. `Stop()` closes admission first and drains the counted callbacks to terminal zero before pipe teardown; callbacks remain nonblocking.
- Tracks pending `ConnectNamedPipe` state under a condition variable. `Stop()` cancels the I/O and waits until the worker has observed terminal overlapped completion before it can close the pipe, event, or stack `OVERLAPPED` storage.
- Requires an authenticated connected session both before and after the nonblocking queue-lock attempt; disconnect clears the queue, so disconnected events cannot cross into a later session.
- Serializes managed connection-state publication, prevents attempts that never acquired the connection gate from publishing disconnected, and maps cancellation/disposal races (including `ObjectDisposedException`) to `Cancelled`.
- Keeps character display names on the current-user local pipe but writes empty source/target account-name fields. Tests inject `Account.1234` into native evidence and prove its bytes are absent from the frame. No API keys, webhooks, nonce values, or credentials are serialized or logged.

### Round 1 verification (2026-08-11)

- `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --filter "CitadelCombatClientTests|ArcBridgeClientLifecycleTests" --no-restore`: 14 passed, 0 failed, 0 skipped.
- `dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --no-restore`: 268 passed, 0 failed, 0 skipped.
- `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1`: 3/3 native lifecycle/converter/real-pipe tests passed and the Release DLL built.
- `ctest --test-dir C:\.gw2citadel-build\arc-extension -C Release -R pipe_server_tests --repeat until-fail:10 --output-on-failure`: 10 consecutive real-pipe runs passed.
- `dumpbin /headers /exports C:\.gw2citadel-build\arc-extension\Release\arcdps_gw2citadel.dll`: PE machine `8664` (AMD64) and exactly two exports, `get_init_addr` and `get_release_addr`.
- `git diff --check`: no whitespace errors.
