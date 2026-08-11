# Third-party notices

The optional exit-crash fixer includes a patched binary derived from `arcdps_bridge` v1.0.4 by Robin Gustafsson. It is distributed under the MIT License. Source: https://github.com/knobin/arcdps_bridge/tree/v1.0.4. Modification: retain the stopped server object until DLL unload to prevent a late-callback use-after-free during Guild Wars 2 shutdown. The source patch and license are included beside the binary.

Projects being evaluated for optional interoperability:

- GW2TacO by BoyC — CC BY-NC 4.0
- ArcDPS Healing Stats by Krappa322 — MIT
- GW2 ArcDPS Boon Table by knoxfighter — MIT
- arcDPS by deltaconnected — separately distributed; no redistribution assumed

## arcDPS extension ABI declarations

GW2Citadel.ArcExtension contains original lifecycle and queueing code. Its ABI-only type and function declarations were derived from the public arcDPS API and EVTC documentation, retrieved 2026-08-11: https://www.deltaconnected.com/arcdps/api/README.txt and https://www.deltaconnected.com/arcdps/evtc/README.txt. No arcDPS implementation code, binary, or other third-party extension code is included or redistributed.

Adding code or assets from any project requires an entry here with copyright, license, source URL, modifications, and distribution terms.
