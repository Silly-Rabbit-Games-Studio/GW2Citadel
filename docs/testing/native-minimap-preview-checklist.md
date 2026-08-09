# Native minimap Preview 2 checklist

Automated verification: 42 tests pass on Windows .NET 9.

Manual checks still required:

- [ ] PvE movement, centering, facing, compass, coordinates, zoom, drag, and resize
- [ ] Map transition and cached/offline tiles
- [ ] PvP current-map display
- [ ] WvW current-map display and documented objective ownership
- [ ] Tyrian phase display
- [ ] Hide/show pauses and resumes cleanly
- [ ] Normal Guild Wars 2 shutdown without an ArcDPS crash report

Marker palette: enemy red, party/squad/guild ally green, friendly player and friendly NPC white. Live actor markers must come from documented supported data and never expose hidden players.
