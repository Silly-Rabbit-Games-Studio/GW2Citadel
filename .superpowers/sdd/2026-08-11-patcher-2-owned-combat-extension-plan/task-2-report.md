# Task 2 report: original native arcDPS lifecycle shell

## Scope delivered

- Added the original `GW2Citadel.ArcExtension` CMake project and a x64 Release build script.
- Added an ABI-only declaration header for the documented arcDPS extension lifecycle and event types.
- Added `CitadelEventSink` lifecycle methods: `Start`, idempotent `Stop`, `AcceptCombat`, and `AcceptAgent`.
- The callback path is `noexcept`, does not allocate through the CRT, does not block when a producer is busy or the fixed 256-event queue is full, and records drops with an atomic counter.
- The DLL exports only `get_init_addr` and `get_release_addr`.

## ABI and safety boundary

- ABI source: https://www.deltaconnected.com/arcdps/api/README.txt
- Event layout source: https://www.deltaconnected.com/arcdps/evtc/README.txt
- Retrieval date pinned in `include/arcdps_extension.h` and `THIRD_PARTY_NOTICES.md`: 2026-08-11.
- The currently documented ABI uses the seven-argument `get_init_addr` and `get_release_addr(uint32_t reason)` forms. No arcDPS binary or implementation code was copied or redistributed.
- The shell does not scan memory, hook private functions, automate input, modify packets, or modify ArenaNet binaries. It does not alter Task 1's managed combat protocol.

## TDD and verification evidence

1. Added the lifecycle test harness before the event sink implementation.
2. Ran `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -TestOnly`; the harness failed as expected with `CitadelEventSink is not implemented.`
3. Implemented the lifecycle shell and reran `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -Configuration Release`.
4. Final result: `1/1` lifecycle tests passed; the generated DLL was checked as PE machine `0x8664` (AMD64).
5. `dumpbin /exports` confirmed exactly two exports: `get_init_addr` and `get_release_addr`.

## Build note

The build script uses `C:\.gw2citadel-build\arc-extension` as a short generated build directory. This avoids the Windows/MSBuild path-length failure caused by a generated build directory inside the deeply nested worktree.

## Fix round 1: release/callback drain

- Test file: `src/GW2Citadel.ArcExtension/tests/extension_lifecycle_tests.cpp`.
- Added deterministic concurrent lifecycle cases that pause a real combat callback (1) before `TryPush` and (2) after the producer flag is cleared. Each test starts a release concurrently, verifies that `Stop` has not completed while the callback gate remains closed, releases the callback, then verifies release completes.
- Added an entry-to-exit `CallbackFlightGuard`. `Stop` closes callback admission, stops the queue, and waits for the atomic in-flight count to drain before `ReleaseExtension` can return.
- Red evidence: `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -TestOnly` failed with `Release must wait for a callback paused before TryPush.` before the guard was added.
- Final command: `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -Configuration Release`.
- Final output: native lifecycle suite passed `1/1`; output DLL is AMD64 (`0x8664`); `dumpbin /exports` reports only `get_init_addr` and `get_release_addr`.

## Fix round 3: timeout-path test cleanup

- Test file: `src/GW2Citadel.ArcExtension/tests/extension_lifecycle_tests.cpp`.
- Added `ReleaseAllPausesThenJoin`, which first releases every armed test gate and only then joins worker threads. All concurrent-harness timeout exits use this common cleanup.
- Added delayed callback-entry coverage: it holds a callback before guard entry, intentionally times out waiting for a later gate, calls common cleanup, and proves the callback returns rather than leaving a join blocked.
- Final command: `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -Configuration Release`.
- Final output: native lifecycle suite passed `1/1`; output DLL is AMD64 (`0x8664`); `dumpbin /exports` reports only `get_init_addr` and `get_release_addr`.

## Fix round 2: rejected callback accounting and shutdown handshake

- Test file: `src/GW2Citadel.ArcExtension/tests/extension_lifecycle_tests.cpp`.
- The callback guard now increments the in-flight counter before admission is decided and retains that count until the callback returns, including when shutdown or the entry lock rejects the callback.
- Added a shutdown-entry signal immediately after `Stop` acquires its callback-entry lock. The existing pause-point tests wait for this signal before asserting that release remains blocked.
- Added a rejected-callback case: it pauses shutdown while the entry lock is held, pauses the rejected callback after guard entry, releases shutdown, and proves release cannot complete until the callback exits.
- Red evidence: `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -TestOnly` failed with `Release must wait for a rejected callback to exit.` before rejected callbacks were retained in the in-flight count.
- Final command: `powershell -ExecutionPolicy Bypass -File scripts\Build-ArcExtension.ps1 -Configuration Release`.
- Final output: native lifecycle suite passed `1/1`; output DLL is AMD64 (`0x8664`); `dumpbin /exports` reports only `get_init_addr` and `get_release_addr`.
