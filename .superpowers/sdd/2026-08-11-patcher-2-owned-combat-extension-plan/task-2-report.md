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
