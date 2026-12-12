# Third-party notices

## Mist War map overviews

Guild Wars 2 map artwork and names belong to ArenaNet and its licensors. GW2Citadel requests map images from their online hosts when displaying a supported map. The data used to position these images comes from the Guild Wars 2 API, the Guild Wars 2 Wiki and the map calibrations published by the GW2 Elite Insights project. Objective ownership comes from ArenaNet's WvW match service. [Guild Wars 2 Wiki](https://wiki.guildwars2.com/wiki/World_versus_World) · [GW2 Elite Insights](https://github.com/baaron4/GW2-Elite-Insights-Parser) · [Guild Wars 2 API](https://api.guildwars2.com/v2/wvw/matches).

The Patcher 2 preview ZIP contains no borrowed provider binary. In particular, it does not redistribute official arcDPS, `arcdps_bridge`, ArcDPS Healing Stats, GW2 ArcDPS Boon Table, or arcdps_unofficial_extras. Official arcDPS is independently obtained from deltaConnected and remains subject to its publisher's terms. ArcDPS Healing Stats may remain separately installed as an optional legacy provider; GW2Citadel neither bundles nor disables it and does not claim its healing data as owned-extension reception.

The source repository retains a legacy optional exit-crash fixer and auditable patch derived from `arcdps_bridge` v1.0.4 by Robin Gustafsson. That legacy binary is not part of the Patcher 2 preview ZIP. It is distributed under the MIT License. Source: https://github.com/knobin/arcdps_bridge/tree/v1.0.4. Modification: retain the stopped server object until DLL unload to prevent a late-callback use-after-free during Guild Wars 2 shutdown.

Projects evaluated for optional interoperability or legacy migration detection:

- GW2TacO by BoyC — CC BY-NC 4.0
- ArcDPS Healing Stats by Krappa322 — MIT
- GW2 ArcDPS Boon Table by knoxfighter — MIT
- arcDPS by deltaconnected — separately distributed; no redistribution assumed

## arcDPS extension ABI declarations

GW2Citadel.ArcExtension contains original lifecycle, event conversion, pipe, and queueing code. Its ABI-only type and function declarations were derived from the public arcDPS API and EVTC documentation, retrieved 2026-08-11: https://www.deltaconnected.com/arcdps/api/README.txt and https://www.deltaconnected.com/arcdps/evtc/README.txt. No arcDPS implementation code, binary, or other third-party extension code is included or redistributed.

Adding code or assets from any project requires an entry here with copyright, license, source URL, modifications, and distribution terms.
