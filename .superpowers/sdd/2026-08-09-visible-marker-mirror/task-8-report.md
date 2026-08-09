# Task 8: Coordinated updater, self-repair, compatibility manifest, and preview package

Status: implemented and locally verified, with live Guild Wars 2 capture/minimize/exit checks unavailable because Guild Wars 2 was not running.

## TDD evidence

- Initial RED: `Invoke-Pester tests\Packaging\VisibleMarkerPackage.Tests.ps1` failed before production changes because `GW2Citadel-Self-Repair.ps1` had no `-LibraryMode` interface.
- The first implementation run reached 17 passing contracts while the still-missing manifest/package boundary remained red.
- A package-build RED exposed that `Compress-Archive -LiteralPath <wildcard>` produced no ZIP and a non-terminating error. The build now uses wildcard-aware `-Path` plus an explicit archive-exists gate.
- A transactional-install RED locked the second destination after the first file had been replaced. The earlier file remained changed, proving rollback order was broken. The installer now replays its backup journal in reverse index order; the regression passes.
- A compatibility RED proved a five-provider-only entry was incorrectly accepted. A stageable build now requires exact SHA-256 entries for arcDPS, bridge, healing, boon, Extras, Citadel client, recognition data, and cache schema.
- GREEN: Pester 3.4.0 package suite passes 26/26.

## Implementation

### Manifest and update scheduler

- Fixed update origin: `https://github.com/gameforgecollective/GW2Citadel`; HTTPS host/path validation rejects lookalikes and arbitrary replacement URLs.
- The WPF application starts the coordinator and an immediate check. Later check starts remain anchored to the startup time at exact 20-minute boundaries rather than waiting 20 minutes after completion. Overlapping ticks are skipped by a single-flight gate, and the coordinator is cancelled and awaited when Citadel exits.
- Only a strictly newer semantic preview/stable version can download. Downloads go to a private `%LOCALAPPDATA%\GW2Citadel\Updater\staging` temporary file, require a 64-character manifest SHA-256 match, and move into versioned staging only after validation.
- Network, missing-file, and hash failures remove partial input and do not touch the installed application or prior staging.
- Both the WPF production path and the retained bounded `-RunUpdateScheduler` path execute the complete signed-manifest/package/deltaConnected/eight-component orchestration. `-MaximumUpdateChecks` provides bounded verification runs for the latter.

### Transactional installation and cache schema

- Installation refuses to run while `ArenaNet`, `Gw2`, `Gw2-64`, or `GW2Citadel` is active. There is no hot replacement.
- The ZIP digest and every extracted file digest are verified before install. Protected/traversal paths are rejected.
- Existing files are copied into a timestamp/GUID backup. Installed files are rehashed. Any copy or post-install validation failure restores earlier files and removes new files created by the failed transaction.
- Disposable marker-cache recognition/frame directories are rebuilt only under the supplied local data root when schema version differs. Settings outside the disposable cache are preserved.

### Game, arcDPS, bridge, and provider boundary

- `Gw2-64.exe`, `Gw2.exe`, `.dat`, and ArenaNet package paths are rejected as managed targets. Game build is read only through file-version metadata. A build change pauses add-on installation while the official launcher or game remains active.
- deltaConnected `.version` and MD5 metadata are read without executing downloads. Version or MD5 changes indicate an update, but MD5 never authorizes staging.
- Local SHA-256 values for the eight-component coordinated set above must exactly match one compatibility entry. The preview contains no invented provider hashes and therefore remains `Compatibility Pending` for new arcDPS/provider sets.
- The retained bridge payload remains exactly `FEEF82565BCA5F0ED72B3CB7C997C9D3BF70F8522E1BA4A6450A9E3B55BC2BA4`. Repair and restore refuse active processes, verify payload/result hashes, and preserve reversible DLL/configuration backups.

### Documentation/version/package

- Informational/package version is `0.2.0-preview.5`; it is explicitly not final or published.
- README/SECURITY document opt-in behavior, supported marker types, approximate alignment, pause/clear conditions, diagnostic confirmation, local-only privacy, ArenaNet risk, updater staging versus install, self-repair, disable, restore, and uninstall cleanup.
- Local build script publishes win-x64 framework-dependent Release files, excludes PDBs, includes the known bridge repair source/license/payload, writes an internal per-file SHA-256 manifest, builds the ZIP, and writes the external fixed-origin preview manifest.

## Verification

- PowerShell parse: 0 errors in self-repair and package scripts.
- Package tests: final fix-round suite passed 39, failed 0 under Pester 3.4.0 (the original Task 8 green checkpoint above was 26/26).
- Full .NET Release solution: 161 passed, 0 failed, including three updater coordinator/lifetime tests and the retained three real named-pipe bridge lifecycle tests for missing/disconnected, rejected/mismatched, and healthy/connected/Closing exit paths.
- Retained bridge shutdown regression: Python launcher is unavailable on this PC; a deterministic PowerShell equivalent inspected the patched `mod_release`, confirmed `Server->stop()` remains and no post-stop `Server.reset()` exists.
- Release publish/package build: exit 0. The first clean publish displayed pre-existing nullable warnings in unrelated files; no build error occurred.
- ZIP file manifest/digest extraction test: passed.
- Extracted Windows startup smoke: real preview process created its main window, accepted normal close, and exited 0.
- `git diff --check`: passed (Git reported only normal future LF-to-CRLF conversion notices).

## Preview artifact

- ZIP: `artifacts\preview\GW2Citadel-Visible-Marker-Mirror-v0.2.0-preview.5-win-x64.zip`
- SHA-256: `FE03A80D481D5902B001C3A0F361A628C686619A1C0106BB925D5CEC1AF69295`
- External manifest: `artifacts\manifests\GW2Citadel-visible-marker-preview.json`
- Publication: local only; no GitHub release or asset was created.

## Limitations and concerns

- Guild Wars 2 was not running, so cropped-capture manual confirmation, minimize/map-change/game-exit clearing against the real client, live north-up/rotating alignment, and live character-select/open-world bridge shutdown remain unverified. Automated marker/capture and WPF lifecycle coverage from Tasks 1-7 remains green.
- The manifest has preview-publisher authentication through a detached ECDSA P-256/SHA-256 signature and pinned public certificate. This is deliberately separate from Windows Authenticode: `GW2Citadel.exe` remains `NotSigned`, so Windows reputation warnings remain possible.
- No complete approved arcDPS/healing/boon/Extras/client/recognition/cache compatibility set exists in the supplied artifacts, so automatic provider staging intentionally remains pending.

## Fix round 1/5 evidence (appended 2026-08-09)

### Focused RED to GREEN

- The first fix-focused Pester run had 28 passing and 5 failing contracts: port 8443 was accepted, detached-signature verification did not exist, pending installation did not exist, eight-component production orchestration did not exist, and the production signed path did not exist.
- The initial coordinator test build failed because `GW2Citadel.Updates` did not exist. After the WPF-owned lifetime/coordinator implementation, all three focused .NET tests passed.
- The restore CLI fixture was strengthened to include an already healthy bridge/configuration. It then proved that the healthy early return bypassed `-Restore`; restore now executes first and the child-process CLI regression passes.
- A fixed-cadence RED attempted to supply a deterministic clock and failed because the scheduler had no clock/cadence anchoring. The green regression proves a check completing seven minutes after startup waits thirteen minutes, not twenty, for the next boundary.
- An exact-set RED showed that a ninth or duplicate component was accepted. Both manifest validation and runtime gating now require exactly eight unique, named components.
- Final focused result after rebuilding: Pester 3.4.0 passed 39/39; updater coordinator/lifetime filter passed 3/3.

### Automatic WPF lifetime and production orchestration

- `App.OnStartup` creates and starts `UpdateApplicationLifetime`; the first check starts immediately. `FixedUpdateCadence` schedules startup + 20 minutes, +40 minutes, and so on. `UpdateCoordinator` skips a tick while one check is active.
- `App.OnExit` cancels and awaits the coordinator before launching the post-close helper. The helper waits for the Citadel process and refuses replacement until `ArenaNet`, `Gw2`, `Gw2-64`, and `GW2Citadel` are all closed; it exits without change when there is no pending plan.
- The production runner verifies a signed local manifest or downloads and verifies the detached remote signature before parsing/trusting any manifest URL, version, or hash. It then stages a newer verified Citadel ZIP, reads deltaConnected version/MD5 change metadata, hashes the downloaded official arcDPS DLL with SHA-256, requires one exact game-build/eight-component entry, stages the set, and writes one post-close pending plan.
- The exact gate is: arcDPS, retained bridge, healing provider, boon provider, Extras, Citadel client, recognition data, and cache schema. Staging alone does not replace active files. Package/provider installers reverify staged and installed hashes, create timestamp/GUID backups, journal changes, and reverse-roll back on failure.
- The shipped manifest has zero compatibility sets. No provider URL or hash was invented, so observed provider builds remain `arcDPS update found - compatibility pending`.
- Protected ArenaNet executables, DAT/package files, and path traversal remain rejected. Only the official Guild Wars 2 launcher is allowed to patch ArenaNet-owned game files.

### Detached preview-publisher signature

- A dedicated current-user Windows CNG key named `GW2Citadel-VisibleMarker-Preview-P256` was generated outside the repository. It reports algorithm `ECDSA_P256`, 256 bits, `IsMachineKey=False`, and `ExportPolicy=None`; no private bytes were printed, exported, packaged, or committed.
- The build fails with a `BLOCKED` error when that external signing key is unavailable. It signs the exact final manifest bytes and commits/packages only the public trust material as appropriate.
- Public certificate: `trust\visible-marker-preview-signing-public.cer`; SHA-256 `54A83EC0A3614FCCE02029AFE0CC58ECA85BD85392E70B92D31DA35143462638`; repository copy has `HasPrivateKey=False`.
- Detached signature: `artifacts\manifests\GW2Citadel-visible-marker-preview.json.sig`; 64 bytes; SHA-256 `30BE09FFBE60E5D55D3ED3F75CE3877815F6EB066485F024405BE8DFB779AED5`.
- Manifest SHA-256: `234CA64B0B2A790BD343E5BBEA78856E3DAAC32CAF6864E381E26C10AD6AFC13`. Real verification passes; an unsigned manifest and a one-byte/tamper change are rejected before parsing.
- Repository URLs require HTTPS, exact host `github.com`, exact case-sensitive `/gameforgecollective/GW2Citadel` path prefix, and effective port 443. The port 8443 rejection regression passes.
- This is local-preview publisher authentication, not Windows Authenticode. `Get-AuthenticodeSignature` reports the preview executable `NotSigned`.

### Final build and smoke evidence

- Release build/package script: exit 0; only pre-existing nullable warnings in unrelated source files were emitted.
- PowerShell parser: 0 errors across self-repair and build scripts.
- Package inspection: 18 ZIP entries; required executable, self-repair, file manifest, and pinned public certificate present; no PDB/log/cache/debug files or stale external feed manifest/signature embedded; executable product version `0.2.0-preview.5`.
- External manifest reports `published=false`, zero compatibility sets, and a ZIP hash matching the actual archive.
- Full Release suite: final bounded run passed 161/161 with a 30-second hang diagnostic (reported test duration 1 second). One earlier minimal-logger invocation stalled in the test host without test output and was stopped after 244 seconds; it produced no test failure and did not reproduce in either bounded full rerun.
- Pester package/updater suite after final rebuild: 39/39 passed in 6.42 seconds.
- Extracted lifecycle smoke: signature valid, all 17 internally listed package files rehashed successfully, no local feed manifest was bundled, a real WPF main window was reached, normal close was accepted, and zero application/updater processes remained. Guild Wars 2 and the ArenaNet launcher were confirmed absent before launch.
- Final ZIP size: 525,396 bytes. Final ZIP SHA-256: `FE03A80D481D5902B001C3A0F361A628C686619A1C0106BB925D5CEC1AF69295`.
- No GitHub publication, release, or asset upload occurred.

### Focused review resolution

- Independent review identified that development-local manifest defaults could obscure whether packaged production uses `releases/latest`. The default local path was removed; local signed files are used only when both paths are explicitly supplied. The final ZIP contains no local feed manifest/signature, and the production integration test records requests for the fixed remote manifest and its `.sig` before one metadata poll.
- The same review identified lexical-only root containment. Root/path validation now rejects any existing reparse-point ancestor, and a real junction escape regression passes.
- The review questioned runtime deltaConnected polling. Inspection showed the production path already calls `Get-DeltaConnectedArcDpsMetadata`, compares official version and MD5 only as change signals, then requires downloaded DLL SHA-256 for authorization. A new production integration assertion records exactly one metadata call and confirms no MD5 authorization path.
- Additional trust-boundary audit found that a mutable pending JSON plan needed to retain signed provenance. Production now snapshots the already verified manifest/signature into private updater state. Post-close installation re-verifies that signature and reauthorizes newer version, package basename/hash, exact eight unique entries, SHA-256 values, fixed component scopes/relative paths, current game build/root, staging containment, and final target containment. Unsigned/injected plans, downgrades, and junction escapes have focused regressions.
