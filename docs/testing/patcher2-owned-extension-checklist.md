# Patcher 2 owned-extension preview release gate

Artifact target: `GW2Citadel-Patcher2-v0.2.0-preview.13-win-x64.zip`

This checklist records the evidence available for the two-provider preview. `Official arcDPS` and `GW2Citadel Extension` are the only required providers for the owned combat-data path. ArcDPS Healing Stats may remain separately installed as an optional legacy provider; it is not packaged, migrated, or a healing source owned by GW2Citadel. A `NOT TESTED` live gate blocks a final release, but the artifact may be shared as a clearly disclosed testing preview.

| Gate | Status | Evidence / limitation |
|---|---|---|
| Clean install from a newly extracted ZIP | PASS | Automated clean extraction starts the packaged x64 companion, observes its main window, requests normal window close, and receives exit code 0. This validates the companion package only; it does not replace the live GW2 startup gate. |
| Legacy-provider migration, preserving optional healing | NOT TESTED | No disposable live legacy Guild Wars 2 add-on installation was available. Automated exact-allowlist migration and rollback tests confirm healing DLL/config preservation but do not replace this live gate. |
| Guild Wars 2 startup with the two-provider layout | NOT TESTED | Requires a live Guild Wars 2 session with official arcDPS installed separately. |
| Combat event reception | NOT TESTED | Requires live arcDPS callbacks from Guild Wars 2. |
| Owned healing event reception | NOT APPLICABLE | The owned extension has no documented live healing source in this preview and the companion does not claim one. |
| Optional legacy Healing Stats behavior | NOT TESTED | Requires a separately installed third-party provider and live Guild Wars 2 confirmation; it is outside the packaged owned path. |
| Boon event reception | NOT TESTED | Requires live arcDPS callbacks from Guild Wars 2. |
| Minimize and restore | NOT TESTED | Requires live visual confirmation with Guild Wars 2. |
| Map change | NOT TESTED | Requires live MumbleLink and map-transition confirmation. |
| Normal Guild Wars 2 exit | NOT TESTED | Requires a live Guild Wars 2 shutdown cycle. |
| Incompatible-build simulation | PASS | Managed and Pester tests verify unknown builds keep the warning visible, preserve an independent verified-update action, journal the exact owned-extension disable/re-enable, refuse mutation while relevant processes run, and recover interrupted moves while safe features remain available. |
| Waiting-for-exit update | PASS | Managed and Pester tests verify process gates and authenticated post-close installation boundaries. |
| Transaction rollback | PASS | Pester migration/update tests verify validation failure, interrupted transaction recovery, and complete rollback. |
| Diagnostics redaction | NOT TESTED | Automated privacy checks are supporting evidence only; no live diagnostic export was available. |

## Final-release decision

**BLOCKED.** The signed compatibility manifest is unpublished and uses synthetic GW2 build `170001` evidence. Live Guild Wars 2, provider-event, optional legacy-healing, visual, shutdown, migration, and diagnostic gates remain unavailable. Do not publish this artifact or relabel it as a final release.
