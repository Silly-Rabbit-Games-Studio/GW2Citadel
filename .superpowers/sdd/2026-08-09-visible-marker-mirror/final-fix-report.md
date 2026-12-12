# Visible Marker Mirror final fix report

Status: all automatable gates for the final correction wave pass. The preview remains local, unpublished, Authenticode-unsigned, and fail-closed for provider compatibility. The real Guild Wars 2 recognition and shutdown matrix remains explicitly blocked as described below.

This report covers the two critical, eleven important, and four minor findings from the final review package. It records local engineering evidence only; it does not claim live Guild Wars 2 accuracy or publication.

## Safety boundary retained

- The implementation remains an external, read-only companion. It does not inject into Guild Wars 2, scan process memory, automate input, infer hidden state, or write ArenaNet-owned files.
- Compatibility authorization still requires the pinned detached ECDSA signature and exact SHA-256 values. MD5/version metadata remains a change signal only.
- No provider hash or recognition evidence was invented. The signed preview manifest has zero compatibility sets and remains `Compatibility Pending`.
- No private gameplay screenshot or user frame was added. No GitHub release, asset upload, or other publication occurred.

## Finding resolution

### Critical 1: standalone Mumble mapping ownership

`MumbleLinkReader` now creates or opens and retains the complete 5,460-byte named `LinkedMem` mapping with read/write mapping ownership. Parsing uses a 1,364-byte read-only accessor. The mapping name is injectable for isolation. `TryReadCreatesAndRetainsCompleteMappingWithoutAnotherConsumer` starts with no publisher or other Mumble consumer, causes the reader to create the mapping, opens it independently, and writes the last byte at offset 5,459 to prove the complete object exists and remains owned.

### Critical 2: real `context_len=48` layout

The 48-byte value is treated as the base instance-comparison prefix, not as the readable limit for Guild Wars 2's fixed compass extension. Map type, shard, instance, build, compass dimensions, rotation, continent/map coordinates, scale, and process ID are parsed from their supported fixed offsets in the complete structure. Finite-number, size, positive-scale, and process-ID plausibility checks fail closed. A real-layout-shaped fixture with `context_len=48` proves the fixed extension is read, while truncated and implausible fixtures remain rejected.

### Important 1: competitive coordinates

Mumble state now includes map type and competitive classification. `MarkerAnchorResolver` uses `AvatarPosition` only when it can convert through current, matching `MapMetadata`; otherwise competitive WvW/PvP state fails closed. The legacy player-continent fallback is available only for safe non-competitive state. Tests cover valid conversion, mismatched metadata, and competitive stale-coordinate rejection, preventing phantom positions.

### Important 2: location identity and queued WPF work

`MumbleLocationKey` carries process ID, map ID, shard ID, and instance ID through state, render snapshots, presentation snapshots, and the WPF view. Any key change resets marker state. `MarkerPresentationGate` rejects queued success or failure callbacks after a newer generation, a location change, stop, or hide, so prior-map callbacks cannot repaint the current map.

### Important 3: resize, render generations, and Mumble liveness

`RenderGenerationGate` keys work by location, zoom, and viewport dimensions. Resize, zoom, or location changes issue a new generation and supersede older render work; same-position ticks can coalesce safely. WPF presentation accepts only the current generation/key. `MumbleLinkReader` now rejects a dead published process immediately and a frozen UI tick after the bounded stale interval, closes the stale mapping, and requires a reopened/advanced publisher. Capture target ownership is released immediately on disconnect.

### Important 4: crash-atomic updater

The updater now writes a schema-2 write-ahead journal durably before the first mutation. Durable state/file helpers use sibling temporary files, write-through streams with `Flush(true)`, and atomic replace when a destination exists (or same-volume move when it does not). Files and trees are staged beside their destinations. Every journal entry is bound to the exact target allowlist derived from the signed pending plan, including game-build and signed-set identity; broad root membership alone is never authorization. Protected ArenaNet paths, duplicate targets, noncanonical or reparse-backed backup roots, and backup bytes whose recorded SHA-256 no longer matches are rejected before recovery mutates anything. Recovery is process-gated and, when needed before application launch, is handed to a bounded external helper rather than running unsafe game add-on restoration inside a live app process. Failure-injection tests prove interrupted work rolls back application, provider, cache-schema, and disposable-cache state.

### Important 5: immutable coordinated plan

A pending plan is write-once. Later checks cannot replace an existing coordinated transaction with an empty or different provider list. Acceptance requires exactly the eight required unique component names, not merely eight unique arbitrary names: arcDPS, bridge, healing, boon, Extras, Citadel client, recognition data, and cache schema. When both an application package and an exact provider set are available, production persists and installs the package-only transaction first, then re-observes and stages the exact signed eight-component provider follow-up; it never persists a deterministically uninstallable combined transaction. Cache-schema bytes are canonical and deterministic, without a per-install timestamp, so their SHA-256 can be signed. Signed recognition data owns its disposable-cache child path and may be reused only from the prior exact, rehashed signed staging object after package cleanup. A real two-phase regression installs the package and then executes the second production check.

### Important 6: shutdown/install races

The WPF application and PowerShell installer share an exclusive cross-process app/install lock. Process identity is freshly rechecked immediately before every package or provider replacement, rather than only once before a batch, and incomplete recovery observes the same GW2/launcher safety gate. The killed child updater is awaited with its own separate bounded token. Pending plans, consumption markers, and observation/transaction state use durable sibling-temporary write, flush, and atomic-replace semantics.

### Important 7: ZIP time-of-check/time-of-use

The downloaded ZIP is copied while guarded into a private ACL-restricted staging directory. The exact private snapshot is SHA-256 verified, held against writers during expansion, and rehashed before mutation. The source archive can change after the snapshot without changing the bytes expanded or authorized; the failure-injection regression proves this boundary.

### Important 8: compatibility set identity and path/binary policy

Compatibility staging is keyed by a signed set digest that incorporates game build and every component name, scope, relative path, and SHA-256. Selection requires the exact observed same-build set; it is not the first same-build entry. Each component has an exact scope/path allowlist. Windows trailing-dot/space aliases, alternate data streams, multi-extension reserved-device stems (including superscript COM/LPT aliases), traversal, reparse escapes, unexpected staged children, and protected ArenaNet aliases are rejected. Binary policy is keyed unconditionally by component identity rather than the source filename extension, so renaming invalid bytes to `.bin` cannot bypass PE format, x64 architecture, DLL characteristics, maximum-size, and required-export checks where feasible.

### Important 9: authoritative version

The project file is the single version authority at `0.2.0-preview.6`; SDK-generated assembly metadata is used and manual competing attributes were removed. The package build validates the version grammar before constructing or cleaning any artifact path, rejects reparse-backed publish/preview roots, passes both `Version` and `InformationalVersion`, then verifies the published and packaged DLL `ProductVersion` is exactly the requested manifest version. Packaging fails on a mismatch. A real packaging RED also exposed PowerShell script-scope parameter collision during this assertion; the assertion now loads repair helpers inside isolated function scope.

### Important 10: bridge closing protocol

The bridge client treats `Closing` case-insensitively, publishes disconnected once, and exits/backoffs after the server close rather than reconnecting in a tight loop. Named-pipe tests exercise the actual legacy v1 lowercase `closing` and v2 uppercase `Closing` frames. Source inspection of the retained v1.0.4 patch confirms `Server->stop()` remains and the post-stop `Server.reset()` is removed.

### Important 11: recognition evidence

Only privacy-safe synthetic PPM fixtures are committed. Fixture-loader tests now cover multiple resolutions/UI scales, quarter-turn rotation, terrain variation, and overlap. Recognizer scratch storage and Windows DIB capture storage are reused where ownership is unambiguous. The managed capture pixel array remains owned by `PixelFrame` and is deliberately not pooled because premature reuse would be unsafe. Sanitized real cropped-minimap fixtures and the live recognition matrix remain blocked; no live accuracy claim is made.

### Minor findings

- Capture throttle time is advanced only after a capture completes successfully; in-flight cancellation no longer consumes the next interval.
- Successful pending-plan application records a durable consumption marker before best-effort deletion, so delete failure cannot cause an already-applied plan to be consumed again.
- Recognition/capture scratch buffers are reused only where lifetime ownership is safe, without changing output behavior.
- The two branch-range trailing-whitespace defects in `ModuleWindow.cs` and `OverlayWindow.cs` were removed; working-tree and branch-range diff checks are clean.

## TDD evidence

The wave began from a green baseline of 161 .NET tests and 45 Pester tests. Regression tests were added before their corresponding production corrections and observed the unsafe or missing behavior:

- Mumble tests reproduced missing standalone mapping ownership, a zeroed `context_len=48` extension, dead-process/frozen-tick connection retention, and implausible fixed fields.
- Runtime tests reproduced competitive stale-coordinate fallback, prior-location queued presentation, stale resize generations, unreleased capture, repeated/lowercase bridge-close behavior, and cancellation throttle consumption.
- Updater tests reproduced non-durable recovery, recovery during a live GW2 process, overly broad journal targets, corrupt backup restoration, split/custom backup roots, junction-backed canonical roots, missing build/set binding, immutable-plan overwrite/wrong component names, missing per-file process checks, mutable archive expansion, same-build set ambiguity, component-extension PE bypass, Windows device aliases (including multi-extension and superscript forms), package/provider target conflicts, and delete-failure re-consumption.
- Two-phase updater tests reproduced an uninstallable package/provider cache-schema overlap and a timestamp-dependent schema hash that prevented the promised follow-up. Package-first coordination, deterministic schema bytes, exact signed recognition-data ownership, and a production second-check regression now cover that flow. A final RED proved a Boolean `schemaVersion` could compare equal to an integer in PowerShell and preserve stale caches; only integral numeric scalars within the supported integer range can now take the preservation path.
- Packaging tests reproduced acceptance of a mismatched binary informational version, path-shaped versions that could redirect cleanup, and junction-backed artifact roots. The real preview build additionally failed at the version assertion because dot-sourced parameters overwrote package-builder paths; isolating helper scope made that same build pass.
- Recognition tests introduced the privacy-safe fixture loader and the broader synthetic coverage without substituting fabricated real-world evidence.

Focused green checkpoints:

- Mumble and real named-pipe bridge lifecycle/protocol: 16 passed, 0 failed.
- Location/render/presentation state: 33 passed, 0 failed.
- Game/bridge safety boundary after the final malformed-schema RED: 9 passed, 0 failed.
- The independent bounded final diff audit reported no actionable blocker after directly checking Boolean, integral, fractional, bounded, overflow, and exponent-overflow schema values.

## Final verification

- Full .NET Release solution: 192 passed, 0 failed, 0 skipped (`--blame-hang --blame-hang-timeout 30s`).
- Full Pester 3.4.0 suite after the final preview rebuild: 77 passed, 0 failed, 0 skipped, 0 pending, 0 inconclusive in 37.77 seconds.
- Standalone Mumble integration: complete 5,460-byte mapping created and retained without another consumer; included in the green .NET suite.
- Bridge protocol: real named-pipe v1 lowercase and v2 uppercase terminal frames pass; disconnect is emitted once. Retained shutdown patch source has `Server->stop()` and no post-stop `Server.reset()`.
- Updater crash/failure injection: journal interruption/recovery, exact signed target authorization, backup-hash corruption, game-process recovery gating, canonical/reparse-safe backup roots, immutable package-first coordination, real exact-eight follow-up, per-file process races, private archive snapshot, package/provider ownership, rollback/retry, deterministic/invalid cache-schema handling, and durable plan-consumption cases pass in Pester.
- PowerShell syntax: all 4 tracked `.ps1` files parse with 0 errors.
- Package/signature/version: pinned detached signature verifies; manifest is `published=false`; compatibility set count is 0; ZIP SHA-256 matches the signed manifest; all 18 extracted files are expected and all 17 internally inventoried SHA-256 values pass; packaged `GW2Citadel.exe` and `GW2Citadel.dll` both report exactly `0.2.0-preview.6`.
- Extracted WPF startup/close: the real packaged executable created a main window, accepted `CloseMainWindow`, exited normally with code 0, and left no process in the extraction root, no helper process tied to that root, and no active updater journal.
- `git diff --check`: clean before commit. The final committed branch-range check is recorded in the handoff.

## Local preview artifact

- ZIP: `artifacts\preview\GW2Citadel-Visible-Marker-Mirror-v0.2.0-preview.6-win-x64.zip`
- Size: 542,926 bytes
- ZIP SHA-256: `33642FFB65A5185D6C1DBE8AED299CFE218FC5CE403B4F6B87E4DA522A9341DF`
- Manifest SHA-256: `6D666C974BB0ACEDFFB79A5B3626FFE4F9E15A2A1896BCFFE5CFFB37CED64DA1`
- Detached-signature SHA-256: `352E8E54D8EE05E3529039E9F84A4807FABED75445182FB447E41D9A00C74A6E`
- Pinned public-certificate SHA-256: `54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638`
- Publication: local only; `published=false`; no GitHub release or upload.
- Windows Authenticode: executable and DLL report `NotSigned`. Detached preview-manifest verification is green, but Windows reputation warnings remain possible.

## Explicit blockers and residual manual work

- **BLOCKED — privacy-safe real recognition evidence:** no explicitly approved, privacy-reviewed cropped minimap fixture was supplied. Sanitized real fixtures and live resolution/UI-scale/rotation/overlap accuracy remain unverified.
- **BLOCKED — live Guild Wars 2 matrix:** no live confirmation was performed for character select, open world, WvW/PvP, minimize/restore, map/shard/instance transition, frozen Mumble publication after real game exit, or live bridge unload. Automated fail-closed and process lifecycle coverage is green, but it is not a substitute for that matrix.
- **Compatibility Pending:** the signed manifest intentionally contains no exact approved eight-component compatibility set, so provider staging cannot proceed.
- **Not published:** the preview is a locally verified artifact only. GitHub publication was outside scope and was not attempted.
