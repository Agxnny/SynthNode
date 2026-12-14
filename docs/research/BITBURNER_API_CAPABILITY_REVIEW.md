# Bitburner 3.0.2 — capability and integration review

Source research, 2026-12-15. [Inventory](BITBURNER_API_INVENTORY.md) covers 552 RAM entries. No new live tests. Use exact game version and native RAM measurements before module acceptance.

| Group | Eligibility | SynthNode use |
|---|---|---|
| Core hacking | Root, valid target, sufficient level for hack | Small HGW workers; external targeting, prep, batch optimization |
| Network/access | NUKE, port programs, required open ports | Temporary discovery and root agents, desktop topology |
| Process/file/port | Host access, RAM, paths, ownership | Local dispatch, distributed worker agents, result ports; preserve unrelated scripts |
| Player/reset | Ordinary player state; BN5/SF5 for BitNode multipliers | Dashboard, epoch detection, strategic input |
| Cloud | Funds, limits, restrictions | Purchased-server investment/upgrade; guard deletion |
| Hacknet | Ordinary nodes; BN9/SF9 server/hash mode and restrictions | ROI, hash allocation; handle false/Infinity/empty/zero sentinels |
| Stock | WSE/TIX; 4S TIX for forecasts; BN8 or SF8.2 shorting, SF8.3 orders | Market tick agent, desktop strategy/ledger, budget |
| Singularity | BN4/active SF4; scaling RAM | Player work, training, programs, home upgrades, factions, augmentations, resets |
| Formulas | Formulas.exe for calculations; verify mock exceptions | Validate external mathematical models against native oracle; respect unlocks |
| Coding contracts | Contract availability and attempts | Discover, retrieve, solve externally and submit carefully |
| Gang | BN2/SF2 eligibility, faction, karma, restrictions | Recruitment, equipment, tasks, ascension, territory |
| Bladeburner | BN6/7 or active SF6/7, membership, stats/action requirements | Action/skill/city strategy and cycle-aware agent |
| Sleeves | BN10 or active SF10 (corrected 2026-12-14; previously "owned"); task and purchase restrictions | Recovery, training, company/faction work, augmentation selection |
| Grafting | BN10/SF10, New Tokyo, funds, prerequisites | Compare grafting and normal augmentation paths; coordinate work |
| Corporation | BN3/SF3 eligibility; ownership; office/warehouse unlocks, research | Desktop logistics, finance, products, workforce planning; isolated expensive agents |
| Stanek | Gift eligibility and augmentation | Layout solver, local placement/charging; guard destructive changes |
| IPvGO | Board/turn rules; cheat namespace SF14.2 or second BN14 run | External board search, local moves |
| Darknet | Darkscape through TOR; host/session/program requirements | Separate game-only module, capability and resource telemetry |
| Infiltration | Location/game state | Read difficulty/rewards; no general minigame automation API established |
| UI/format | Generally no progression lock | Supported zero-incremental-RAM tail/page functions are promising for optional panel; test first |

## RAM and scheduling

Base 1.60 GB/thread; hack 0.10, grow/weaken 0.15, scan 0.20, run 1.00, exec 1.30, scp 0.60. Minimal isolated HGW workers 1.70/1.75/1.75 GB if no additional charged calls. Prototype measured local-launch kernel 2.60 GB; fresh home 8 GB. getServer 2 GB; getBitNodeMultipliers 4 GB; codingcontract.getContract 15 GB and attempt 10 GB; corporation reads/actions typically 10/20 GB each; sleeves 4 GB each. Avoid persistent expensive probes. Static analysis includes references/imports and may charge identifiers unexpectedly. Dynamic enforcement applies. Use Remote API calculateRam, ns.getScriptRam and in-game mem; ns.getFunctionRamCost for current incremental costs. Avoid document/window 25 GB each. No RAM bypass. Reserve temporary agent headroom; mark stale data when probes cannot run. Use cycle waits instead of aggressive polling. Do not assume older namespace-wide RAM caps.

## Capability registry

Track version/platform, support, actual unlock, eligibility, current measured script RAM, host, available resources, user authorization, health and last successful observation separately. Prefer cheap non-mutating probes (stock.has*, gang.inGang, bladeburner.inBladeburner, corporation.hasCorporation/canCreateCorporation, fileExists for programs, reset info). Distinguish locked, unsupported, invalid, disabled, resource constrained and transient failure. Some APIs return sentinel values rather than throwing. Do not mutate state to test eligibility. Reevaluate after upgrades and resets. Avoid reading restricted information from UI/save internals.

## Control boundaries

Read-only queries and model inputs may be collected within RAM budgets. Actions require validated plans and ownership. Spending, asset deletion, task replacement and progression resets require explicit policies, budgets, reconciliation and authorization. Save export is sensitive. Never expose generic remote function execution. Internal/easter egg functions and overrides are not production automation capabilities. Desktop strategy; game authoritative.

## Remote API

Separate from Netscript, no in-game script RAM charged. Prototype verified deployment, readback, file listing, update, deletion and calculateRam; see [experiment](COMMUNICATION_FEASIBILITY_PROTOTYPE.md) for coverage. No script launch or inherent authentication. Source exposes metadata, server/file bulk methods and full save; avoid broad sensitive collection. Loopback, ownership checks and authenticated runtime channel for game actions.

## Limitations

Initial inventory has namespace-level and selected call-specific progression flags, not fully audited per-function predicates. Validate overloads, async behavior, errors/sentinels, deprecated aliases, exact restrictions and bundled RAM for each module. Verify catalog exceptions, formula mock gates, Darknet discovery exceptions, sleeve purchase/memory rules, Stanek acceptance and corporation sub-unlocks. No production implementation or architecture decision accepted by this research.
