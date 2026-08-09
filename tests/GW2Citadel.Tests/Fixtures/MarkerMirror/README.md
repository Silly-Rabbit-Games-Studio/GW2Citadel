# Marker mirror fixtures

These fixtures are synthetic, privacy-safe minimap crops. They contain no Guild Wars 2 map art, account or character names, chat, API keys, player coordinates, or unrelated screen content.

- `north-up-synthetic.ppm` is a 15-by-15 north-up crop with a generated pink diamond on flat terrain-colored pixels.
- `rotating-synthetic.ppm` is a 15-by-15 rotating-minimap crop with a generated gold star on a diagonal two-tone terrain pattern.

The portable pixmap (`P3`) format keeps every source pixel reviewable as plain text. Automated tests load both files and also generate privacy-safe resolution, UI-scale, quarter-turn, terrain, and overlap cases entirely in memory. They never perform screen capture, OCR, player-name inspection, or hidden-state inference.

Sanitized real cropped minimap fixtures and the live alignment matrix remain **BLOCKED** until an explicitly approved, privacy-reviewed crop is available. No user screenshot or private gameplay frame is committed by this test set.
