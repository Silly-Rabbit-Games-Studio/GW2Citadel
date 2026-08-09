# GW2Citadel preview.9 in-game checklist

Automated verification: 42 tests pass on Windows .NET 9.

Manual checks still required:

- [ ] PvE movement, centering, facing, compass, coordinates, zoom, drag, and resize
- [ ] Map transition and cached/offline tiles
- [ ] PvP current-map display
- [ ] WvW current-map display and documented objective ownership
- [ ] Tyrian phase display
- [ ] Hide/show pauses and resumes cleanly
- [ ] Normal Guild Wars 2 shutdown without an ArcDPS crash report
- [ ] All six statistics tabs open in order: Combat, Healing, Boons, NPCs, Siege, Real Time
- [ ] Column Detail slider switches Essential, Standard, and Detailed columns
- [ ] Column Detail selection survives closing and reopening GW2Citadel
- [ ] Reset Encounter clears all five encounter tables but leaves Real Time history
- [ ] Clear Real Time Feed clears diagnostics without resetting encounter totals
- [ ] Bridge disconnect/restart reconnects once without duplicate or replayed rows
- [ ] Statistics window minimizes, restores, drags, and resizes normally
- [ ] Combat target and profession match the visible encounter
- [ ] Healing player, target, profession, skill/effect, healing, and HPS populate from the provider
- [ ] Boon rows and durations populate only from supported provider events

Marker palette: enemy red, party/squad/guild ally green, friendly player and friendly NPC white. Watchtower, Sentry, Mist Sentry Turret, Target Painter Trap, and Sniff reveals are visible only to the owning/deploying team and only when a documented source supplies the position. Sniff never exposes stealthed enemies. Live actor markers never expose hidden players.
