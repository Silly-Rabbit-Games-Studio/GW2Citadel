# Marker mirror fixtures

These fixtures are synthetic, privacy-safe minimap crops. They contain no Guild Wars 2 map art, account or character names, chat, API keys, player coordinates, or unrelated screen content.

- `north-up-synthetic.ppm` is a 15-by-15 north-up crop with a generated pink diamond on flat terrain-colored pixels.
- `rotating-synthetic.ppm` is a 15-by-15 rotating-minimap crop with a generated gold star on a diagonal two-tone terrain pattern.

The portable pixmap (`P3`) format keeps every source pixel reviewable as plain text. These files document the permitted fixture boundary; the recognition tests construct equivalent cropped frames directly in memory and never perform screen capture, OCR, player-name inspection, or hidden-state inference.
