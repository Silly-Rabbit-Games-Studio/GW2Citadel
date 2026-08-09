# Complete Edition Add-on Update Manager Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a user-approved, rollback-safe update manager for arcDPS and explicitly supported providers in GW2Citadel Complete Edition v0.2.0.

**Architecture:** Each provider has a compiled, reviewable `IAddonUpdateSource` with a strict host allowlist and provider-specific version discovery. A transaction service stages and validates all downloads before backing up or replacing files, then installs atomically and rolls back the entire transaction on failure.

**Tech Stack:** C# 12, .NET 9 WPF, HttpClient, System.Reflection.PortableExecutable, System.Security.Cryptography, System.Text.Json, xUnit

## Global Constraints

- Check automatically but install only after the user presses `Install Updates`.
- Refuse installation while Guild Wars 2 is running.
- Use HTTPS publisher-owned allowlisted hosts only and reject unapproved redirects.
- Never take executable URLs or checksums from issues, comments, Discord, or other user-editable content.
- Validate SHA-256, PE x64 architecture, expected exports, and provider size limits before replacing DLLs.
- Back up every changed file and roll back every provider in the transaction if any step fails.
- Mark providers without stable machine-verifiable distribution as `Manual installation required`.

---

### Task 1: Define Provider and Trust Models

**Files:**
- Create: `src/GW2Citadel/Updates/AddonProviderId.cs`
- Create: `src/GW2Citadel/Updates/AddonUpdateCandidate.cs`
- Create: `src/GW2Citadel/Updates/IAddonUpdateSource.cs`
- Create: `src/GW2Citadel/Updates/TrustedSourcePolicy.cs`
- Test: `tests/GW2Citadel.Tests/Updates/TrustedSourcePolicyTests.cs`

**Interfaces:**
- `IAddonUpdateSource.ProviderId`, `Task<AddonUpdateCandidate> CheckAsync(InstalledAddon installed, CancellationToken token)`.
- `TrustedSourcePolicy.ValidateRequest(Uri initial, Uri final)` permits HTTPS and an exact provider host allowlist only.

- [ ] **Step 1: Write failing source-policy tests**

Test HTTPS allowlisted host acceptance, HTTP rejection, deceptive subdomain rejection, unapproved redirect rejection, IP-literal rejection, embedded-credential rejection, and Unicode/punycode host normalization.

- [ ] **Step 2: Verify RED, implement strict URI validation, and verify GREEN**

Run: `dotnet test tests\GW2Citadel.Tests --filter TrustedSourcePolicyTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Updates tests/GW2Citadel.Tests/Updates/TrustedSourcePolicyTests.cs
git commit -m "Define trusted add-on update sources"
```

### Task 2: Detect Installed Providers and Versions

**Depends on:** Task 1.

**Files:**
- Create: `src/GW2Citadel/Updates/InstalledAddonScanner.cs`
- Create: `src/GW2Citadel/Updates/InstalledAddon.cs`
- Test: `tests/GW2Citadel.Tests/Updates/InstalledAddonScannerTests.cs`

**Interfaces:**
- Produces: `IReadOnlyList<InstalledAddon> Scan(string gameDirectory)` with provider ID, path, SHA-256, file version, PE architecture, and exports.

- [ ] **Step 1: Write failing safe-path and detection tests**

Use fixture DLLs for arcDPS, bridge, healing, and boon filenames. Assert paths outside the resolved game directory are rejected and duplicate provider files are reported as conflicts rather than selected arbitrarily.

- [ ] **Step 2: Verify RED, implement read-only scanning, and verify GREEN**

Read PE metadata without loading DLLs into the process. Run: `dotnet test tests\GW2Citadel.Tests --filter InstalledAddonScannerTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Updates/InstalledAddon.cs src/GW2Citadel/Updates/InstalledAddonScanner.cs tests/GW2Citadel.Tests/Updates/InstalledAddonScannerTests.cs
git commit -m "Detect installed arcDPS providers safely"
```

### Task 3: Locate Guild Wars 2 Automatically

**Files:**
- Create: `src/GW2Citadel/Updates/GameInstallationLocator.cs`
- Create: `src/GW2Citadel/Updates/GameInstallation.cs`
- Test: `tests/GW2Citadel.Tests/Updates/GameInstallationLocatorTests.cs`

**Interfaces:**
- Produces: `IReadOnlyList<GameInstallation> FindInstallations()` and `bool TryValidate(string directory, out GameInstallation installation)`.

- [ ] **Step 1: Write failing precedence and validation tests**

Test running `Gw2-64.exe` precedence, saved-path revalidation, registry and shortcut candidates, default folders, case-insensitive duplicate normalization, invalid folders, one-result auto-selection, and multiple-result user-choice state. Assert the locator never requests a recursive whole-drive enumeration.

- [ ] **Step 2: Verify RED and implement read-only discovery**

Resolve the executable's full path and validate `Gw2-64.exe` as a Windows x64 PE. Store only the selected directory in normal GW2Citadel settings. Run: `dotnet test tests\GW2Citadel.Tests --filter GameInstallationLocatorTests`.

- [ ] **Step 3: Integrate detection into the updater coordinator**

Use the sole valid result automatically. Present a selection dialog for multiple results and a validated folder picker for no results. Do not begin provider scanning until one installation is validated.

- [ ] **Step 4: Run all update tests and commit**

```powershell
git add src/GW2Citadel/Updates/GameInstallationLocator.cs src/GW2Citadel/Updates/GameInstallation.cs tests/GW2Citadel.Tests/Updates/GameInstallationLocatorTests.cs
git commit -m "Locate Guild Wars 2 installations automatically"
```

### Task 4: Implement Explicit Provider Sources

**Files:**
- Create: `src/GW2Citadel/Updates/Sources/ArcDpsUpdateSource.cs`
- Create: `src/GW2Citadel/Updates/Sources/GitHubReleaseUpdateSource.cs`
- Create: `src/GW2Citadel/Updates/Sources/ManualUpdateSource.cs`
- Create: `src/GW2Citadel/Updates/SupportedAddonSources.cs`
- Test: `tests/GW2Citadel.Tests/Updates/AddonUpdateSourceTests.cs`

**Interfaces:**
- Produces candidates for arcDPS and reviewed GitHub-release providers; returns `ManualInstallationRequired` when stable validation data is unavailable.

- [ ] **Step 1: Write failing response-fixture tests**

Test a valid official arcDPS response, a reviewed GitHub release asset, a prerelease rejection, a renamed/missing asset, a redirect to an unapproved host, rate limiting, and malformed version/checksum content.

- [ ] **Step 2: Verify RED, implement sources with injected HttpClient, and verify GREEN**

Do not scrape arbitrary HTML for executable links. GitHub sources use the repository's release API and exact reviewed asset-name rules. Run: `dotnet test tests\GW2Citadel.Tests --filter AddonUpdateSourceTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Updates/Sources src/GW2Citadel/Updates/SupportedAddonSources.cs tests/GW2Citadel.Tests/Updates/AddonUpdateSourceTests.cs
git commit -m "Add reviewed provider update discovery"
```

### Task 5: Validate Staged DLLs

**Files:**
- Create: `src/GW2Citadel/Updates/AddonBinaryValidator.cs`
- Create: `src/GW2Citadel/Updates/AddonValidationResult.cs`
- Test: `tests/GW2Citadel.Tests/Updates/AddonBinaryValidatorTests.cs`

**Interfaces:**
- Produces: `AddonValidationResult Validate(string file, AddonUpdateCandidate candidate, ProviderBinaryPolicy policy)`.

- [ ] **Step 1: Write failing binary validation tests**

Test expected SHA-256, x64 PE machine type, maximum file size, required arcDPS exports, zero-byte file rejection, managed/non-PE mismatch, and a hash mismatch.

- [ ] **Step 2: Verify RED, implement read-only PE validation, and verify GREEN**

Use `PEReader`; never execute or load the staged DLL. Run: `dotnet test tests\GW2Citadel.Tests --filter AddonBinaryValidatorTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Updates/AddonBinaryValidator.cs src/GW2Citadel/Updates/AddonValidationResult.cs tests/GW2Citadel.Tests/Updates/AddonBinaryValidatorTests.cs
git commit -m "Validate staged add-on binaries"
```

### Task 6: Install Updates as One Recoverable Transaction

**Files:**
- Create: `src/GW2Citadel/Updates/AddonUpdateTransaction.cs`
- Create: `src/GW2Citadel/Updates/AddonBackupManifest.cs`
- Test: `tests/GW2Citadel.Tests/Updates/AddonUpdateTransactionTests.cs`

**Interfaces:**
- Produces: `Task<AddonUpdateResult> InstallAsync(string gameDirectory, IReadOnlyList<ValidatedAddonUpdate> updates, CancellationToken token)` and `Task<AddonUpdateResult> RestoreAsync(string backupDirectory, CancellationToken token)`.

- [ ] **Step 1: Write failing transaction tests**

Assert game-running refusal, all-downloads-before-writes ordering, timestamped backup creation, atomic replacement, installed-hash verification, complete rollback after the second of three replacements fails, and restoration from the saved manifest.

- [ ] **Step 2: Verify RED, implement transaction staging/backups/rollback, and verify GREEN**

Resolve every path under the game directory with `Path.GetFullPath` and ordinal case-insensitive containment checks. Run: `dotnet test tests\GW2Citadel.Tests --filter AddonUpdateTransactionTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Updates/AddonUpdateTransaction.cs src/GW2Citadel/Updates/AddonBackupManifest.cs tests/GW2Citadel.Tests/Updates/AddonUpdateTransactionTests.cs
git commit -m "Install provider updates with full rollback"
```

### Task 7: Add the Complete Edition Update Interface

**Files:**
- Create: `src/GW2Citadel/UpdatesWindow.cs`
- Modify: `src/GW2Citadel/ToolsWindow.cs`
- Modify: `src/GW2Citadel/Core/CitadelSettings.cs`
- Test: `tests/GW2Citadel.Tests/Updates/UpdateCoordinatorTests.cs`

**Interfaces:**
- Produces: rows with provider, installed version, available version, status, verification, and selection; commands `Check for Updates`, `Install Updates`, and `Restore Previous Add-ons`.

- [ ] **Step 1: Write failing coordinator-state tests**

Assert `Update available`, `Up to date`, `Manual installation required`, validation error, game-running disabled install, and successful restore states.

- [ ] **Step 2: Verify RED and implement the coordinator**

Automatic checks run at most once every 24 hours by default, use low-priority asynchronous I/O, and can be disabled in settings. No install begins without a user button action.

- [ ] **Step 3: Build the WPF window**

Use a compact table, expandable technical details, trusted-source links, progress, clear error text, and confirmation listing every file to be replaced and backed up.

- [ ] **Step 4: Run full tests and publish build**

Run: `dotnet test GW2Citadel.sln -c Release` and `dotnet publish src\GW2Citadel\GW2Citadel.csproj -c Release -r win-x64 --self-contained false -o artifacts\client`.

- [ ] **Step 5: Commit**

```powershell
git add src/GW2Citadel/UpdatesWindow.cs src/GW2Citadel/ToolsWindow.cs src/GW2Citadel/Core/CitadelSettings.cs tests/GW2Citadel.Tests/Updates
git commit -m "Add Complete Edition add-on updater UI"
```
