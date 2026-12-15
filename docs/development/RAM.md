# RAM measurements (Bitburner 3.0.2)

0.2.0 changes no script's RAM. `p-state` now also returns `exp.hacking`, a field of the `getPlayer()` result it already called; the live 0.2.0 run measured every script at its budget again (see [TEST_RESULTS.md](TEST_RESULTS.md)).

**Measurement.** The **game-measured** values come from the official Remote API's `calculateRam`, which SynthNode calls on every deployment. They were captured in the live browser runs (`tests/live`, Bitburner v3.0.2, commit 5b36fe2) and match the static estimate from `tools/ns-ram-estimate.mjs` exactly. The deployment fails the "matches budget" check if any value changes.

| Script | Role | Measured (GB) | Charged Netscript functions (besides 1.6 base) |
|---|---|---|---|
| `synthnode/kernel.js` | persistent kernel | **3.40** | `exec` 1.3, `kill` 0.5 |
| `synthnode/panel.js` | optional panel | 1.60 | none (`ui.*`, `print`, `clearLog`, ports are free) |
| `synthnode/p-network.js` | probe: topology, hosts, processes | 3.00 | `scan`, `ps`, `hasRootAccess`, the `getServer*` getters, `getHackTime`/`getGrowTime`/`getWeakenTime` |
| `synthnode/p-state.js` | probe: player (including hacking experience from 0.2.0), programs | 2.20 | `getPlayer`, `fileExists` |
| `synthnode/p-reset.js` | probe: BitNode, resets, Source-Files | 2.60 | `getResetInfo` |
| `synthnode/p-target.js` | probe: target analysis | 3.80 | `hackAnalyze`, `growthAnalyze`, `getServerMaxMoney`, `getServerMoneyAvailable` |
| `synthnode/a-root.js` | agent: port openers and NUKE | 2.00 | `brutessh` … `sqlinject`, `nuke`, `fileExists` |
| `synthnode/w-hack.js` | worker | 1.70 | `hack` |
| `synthnode/w-grow.js` | worker | 1.75 | `grow` |
| `synthnode/w-weaken.js` | worker | 1.75 | `weaken` |

## Fresh 8 GB home

| Item | GB |
|---|---|
| Kernel | 3.40 |
| Remaining for probes and agents | 4.60 |
| Largest probe that must fit on home before anything is rooted | 3.00 (network) |
| Panel (optional) | 1.60 |

The live scenario also runs a 1.6 GB player script on home throughout. That leaves 3.0 GB, so probes run one at a time on home until remote hosts are rooted. After that, SynthNode keeps room for two probes (6.8 GB) on one remote host. By default no workers run on home (4 GB headroom).

## Design notes

- Property names that match Netscript function names are charged by the static analyser even when they are not called (for example, a field named `hasTixApiAccess`). The runtime avoids such identifiers. The static test in `tests/runtime/static.test.mjs` fails if the kernel references anything chargeable besides `exec` and `kill`.
- Static RAM is all that is charged; the runtime uses no dynamic RAM overrides.
- "Result received" does not mean the RAM is free. The ledger releases a job's RAM when its result arrives, and the next network snapshot (with the game's `ps`) is authoritative. If the game refuses a launch, the host waits for fresh data.

## Performance (live, browser build)

Measured in the live run of 2026-12-14 (details in [TEST_RESULTS.md](TEST_RESULTS.md)):
- Connection loss on socket close: detected after 845 ms of silence; workers stopped in 0 ms.
- Silent loss: detected by the runtime after 5,006 ms of silence (heartbeat timeout 5 s); workers stopped in 0 ms.
- Fresh save: first hack income within 2 minutes; $208,905 hacked in 10 minutes.
