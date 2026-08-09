# Complete Edition Patcher and Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Package the approved statistics, current-zone map, and add-on updater as reversible, checksum-verified GW2Citadel Complete Edition v0.2.0 and publish a documented GitHub release.

**Architecture:** A transparent PowerShell installer validates the supported client, refuses to patch running processes, creates a recoverable backup, copies staged release files atomically, verifies every hash, and supports restoration. Build and release scripts generate manifests from a clean publish directory and never fetch executable files from editable URLs.

**Tech Stack:** PowerShell 7/Windows PowerShell 5.1 compatible scripting, .NET 9 publish output, SHA-256, GitHub CLI

## Global Constraints

- Never modify Guild Wars 2 or arcDPS files as part of this client feature patch.
- Refuse installation while GW2Citadel is running.
- Create a timestamped backup before replacing any client file.
- Verify the expected original version and every replacement SHA-256.
- Provide tested restore behavior.
- Do not store API keys, webhook URLs, credentials, logs, or local settings in packages.
- Publish only after clean-build and extracted-package verification.

---

### Task 1: Build a Versioned Patch Manifest

**Files:**
- Create: `tools/New-PatchManifest.ps1`
- Create: `src/GW2Citadel.Patcher/PatchManifest.cs`
- Test: `tests/GW2Citadel.Tests/Patcher/PatchManifestTests.cs`

**Interfaces:**
- Produces: `patch-manifest.json` with `PatchVersion`, `SupportedClientSha256`, and `Files[{Path,Sha256,Length}]`.

- [ ] **Step 1: Write failing manifest validation tests**

Test duplicate normalized paths, `..` traversal, rooted paths, invalid SHA-256 length, mismatched file size, and a valid nested path.

- [ ] **Step 2: Verify RED, implement strict validation, and verify GREEN**

Run: `dotnet test tests\GW2Citadel.Tests --filter PatchManifestTests`.

- [ ] **Step 3: Implement deterministic manifest generation**

Sort relative paths ordinally, exclude `.pdb`, logs, cache, settings, and credentials, and write uppercase SHA-256 values with UTF-8 JSON.

- [ ] **Step 4: Commit**

```powershell
git add tools/New-PatchManifest.ps1 src/GW2Citadel.Patcher/PatchManifest.cs tests/GW2Citadel.Tests/Patcher/PatchManifestTests.cs
git commit -m "Add validated GW2Citadel patch manifests"
```

### Task 2: Implement Reversible Patch Installation

**Files:**
- Create: `GW2Citadel-Data-and-Map-Patcher.ps1`
- Create: `tests/Patcher/Patcher.Tests.ps1`

**Interfaces:**
- Command: `GW2Citadel-Data-and-Map-Patcher.ps1 [-InstallPath <path>] [-Restore] [-WhatIf]`.

- [ ] **Step 1: Write failing Pester-style fixture tests**

Create a temporary fake installation and assert: running-process guard stops writes; unsupported client hash stops writes; install creates a backup; corrupted payload stops before replacement; successful install matches manifest; restore returns every original hash; and path traversal is rejected.

- [ ] **Step 2: Run tests to verify RED**

Run: `powershell -NoProfile -File tests\Patcher\Patcher.Tests.ps1`

Expected: FAIL because the patcher does not exist.

- [ ] **Step 3: Implement installation with atomic replacement**

Resolve and validate every target under the selected GW2Citadel directory, copy originals into `GW2Citadel.Backup\<timestamp>`, stage replacements as `.gw2citadel-new`, verify hashes, then rename into place. Write a backup manifest only after originals are safely copied.

- [ ] **Step 4: Implement restore and dry-run modes**

`-Restore` selects the newest valid backup manifest and verifies restored hashes. `-WhatIf` reports actions without copying or renaming files.

- [ ] **Step 5: Run installer tests GREEN**

Run: `powershell -NoProfile -File tests\Patcher\Patcher.Tests.ps1`

Expected: all scenarios PASS and temporary fixtures are removed.

- [ ] **Step 6: Commit**

```powershell
git add GW2Citadel-Data-and-Map-Patcher.ps1 tests/Patcher/Patcher.Tests.ps1
git commit -m "Add reversible statistics and map patcher"
```

### Task 3: Build and Verify Release Archives

**Files:**
- Create: `tools/Build-Release.ps1`
- Modify: `SHA256.txt`
- Modify: `RELEASE_NOTES.txt`
- Modify: `README.md`
- Modify: `THIRD_PARTY_NOTICES.md`

**Interfaces:**
- Produces: `artifacts/release/GW2Citadel-Complete-Edition-v0.2.0.zip` and `GW2Citadel-Complete-Edition-v0.2.0-Patcher-Only.zip`.

- [ ] **Step 1: Add a failing release-layout verification mode**

The script must fail when a required executable, managed DLL, manifest, patcher, README, license, or checksum file is missing and when any listed hash differs after clean extraction.

- [ ] **Step 2: Implement clean build and packaging**

Run `dotnet test`, publish to a newly created staging directory, generate the patch manifest and `SHA256.txt`, create both ZIPs, extract each into a fresh verification directory, and recalculate all hashes.

- [ ] **Step 3: Update documentation**

Document corrected identity behavior, `Attacking You` semantics, provider-only health values, current-map behavior across PvE/PvP/WvW, future-map discovery, official tile caching, Tyrian time, patch installation, restoration, and data-source limitations.

- [ ] **Step 4: Run clean verification**

Run: `powershell -NoProfile -File tools\Build-Release.ps1 -Version 0.2.0 -Edition Complete`

Expected: tests PASS, publish succeeds, both ZIPs extract, every hash matches, and no secret/cache/log file is present.

- [ ] **Step 5: Commit**

```powershell
git add tools README.md RELEASE_NOTES.txt SHA256.txt THIRD_PARTY_NOTICES.md
git commit -m "Prepare verified statistics and map patch release"
```

### Task 4: Perform Manual Game Validation

**Files:**
- Create: `docs/testing/statistics-map-manual-checklist.md`

**Interfaces:**
- Produces: signed-off results for PvE, PvP, WvW, game exit, patch install, and patch restore.

- [ ] **Step 1: Record exact manual scenarios**

Include: hostile `Area` reproduction, named party/squad/guild members, friendly healing and boons, ordinary NPC, pet/summon, siege, incoming attack timeout, NPC health update, PvE map switch, PvP map, each available WvW map, map resize limits, Tyrian phase display, hidden-window CPU behavior, game exit, and restore.

- [ ] **Step 2: Run the game checks**

Mark each scenario Pass/Fail with GW2 build, arcDPS version, bridge version, map ID, and sanitized log reference. Do not include API keys, webhook URLs, or account credentials.

- [ ] **Step 3: Stop on any failure**

Create a reproducible failing test or diagnostic fixture before changing production code. Re-run the relevant automated and manual scenario after the fix.

- [ ] **Step 4: Commit the sanitized checklist**

```powershell
git add docs/testing/statistics-map-manual-checklist.md
git commit -m "Document statistics and map game validation"
```

### Task 5: Publish Through GitHub

**Files:**
- No source changes expected.

**Interfaces:**
- Produces: merged pull request and a non-prerelease GitHub release containing both verified ZIP assets.

- [ ] **Step 1: Confirm repository state**

Run: `git status --short`, `git diff --check`, `dotnet test GW2Citadel.sln -c Release`, and `powershell -NoProfile -File tools\Build-Release.ps1 -Version 0.2.0 -Edition Complete`.

Expected: clean worktree and all checks PASS.

- [ ] **Step 2: Push a release branch and open a pull request**

Use an intentional branch name such as `release/statistics-map-patch`; include test evidence and the provider limitation summary in the pull request body.

- [ ] **Step 3: Merge only after required checks pass**

Verify the merge commit exists on `main` and no release asset was built from an unmerged commit.

- [ ] **Step 4: Create and verify the GitHub release**

Upload both ZIPs, publish their SHA-256 values in the notes, download them back into a clean directory, and confirm the downloaded hashes equal the local verified hashes.
