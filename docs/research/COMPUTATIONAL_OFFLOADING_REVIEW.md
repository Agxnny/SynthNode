# Computational offloading review — per game system

Status: proposed execution boundaries for review, 2026-12-14. Part of the
[runtime boundary review](RUNTIME_BOUNDARY_REVIEW.md). No automation algorithms are implemented here.

Baseline Bitburner v3.0.2. RAM values are incremental GB from
[`RamCostGenerator.ts`](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/Netscript/RamCostGenerator.ts)
(the SynthNode inventory matches it for all 552 entries; review §3). Singularity costs are shown without
SF4 (×16); they fall to ×4 at SF4.2 and ×1 at SF4.3 or in BN4.

## 1. The general rule

Moving a calculation out of the game reduces in-game RAM **only when the in-game alternative is a
charged Netscript helper**. Plain JavaScript arithmetic in a script costs nothing extra, and every
`formulas.*` function already costs 0 GB (gated by owning Formulas.exe). The RAM that matters is the
RAM of the **data-gathering and action calls**, which cannot leave the game. External computation pays
off for other reasons:

- **RAM**: avoiding charged analysis helpers (`hackAnalyze*`/`growthAnalyze*` 1 GB each, IPvGO analysis
  8–16 GB each, Stanek `canPlaceFragment` 0.5, gang/Bladeburner estimators 2–4 GB each).
- **CPU**: heavy searches (batch optimisation, Stanek layout, IPvGO search, corporation planning) would
  otherwise run on the browser's main thread and stall the game loop. This is real even though RAM is
  unchanged.
- **Quality and maintainability**: typed, unit-tested desktop code, history, simulation and explanation.

Two constraints apply everywhere:

- **Progression**: an external model must not produce information the player could not legitimately
  obtain. In particular, reproducing `formulas.*` results before Formulas.exe is owned is equivalent to
  using Formulas.exe without owning it; reproducing 4S forecasts without 4S data is not possible
  legitimately at all. See review §15 and decision proposal D9.
- **Version**: every external model is a copy of game logic and must be pinned to the game version and
  validated against the native oracle (formulas functions, `hackAnalyze`, observed results) when the
  game updates.

## 2. Per-system analysis

Legend for the "RAM ↓" and "CPU ↓" columns: **Yes** = meaningful saving, **Some**, **No**.

| System | Must retrieve | Must stay in-game | Can run externally | RAM ↓ | CPU ↓ | Quality ↑ | Refresh | Latency limits | Version model | Progression | Recommended boundary |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Hacking target selection | Per-server max money, min/current security, growth, required level, root, player hack level | Getters 0.10 each (`getServer` 2.00 if all) | Ranking, expected value per GB·s | Some (avoids `hackAnalyze*` 1 GB) | Some | Yes | Static fields once per epoch; level/money on change | None (minutes scale) | Yes (formulas) | Formulas.exe for what-if values (D9) | CORE ranks from probe data; probe on level-up or root change |
| Basic hacking (early loop) | Target money/security | `hack`/`grow`/`weaken` workers | Thread counts, thresholds | Some | No | Some | Per job completion | Low (seconds) | Yes | Same as above | CORE decides; K launches finite W; no persistent in-game loop |
| HWGW batch optimisation | Durations, player and server state at launch | Workers; duration lookup at launch (`get*Time` 0.05 each) | Batch shape, thread ratios, spacing, RAM packing | Some | **Yes** | **Yes** | Each batch; resync on level-up | Plan in desktop, convert landing times in K (E8) | Yes, strict | Formulas.exe for exact thread maths (D9) | CORE plans whole batches; K converts to `additionalMsec` and launches all at once |
| Distributed thread allocation | Per-host free RAM, cores | `exec` (game admission is final) | Bin packing, fragmentation handling | No | Yes | Yes | Per plan | Plan may be stale; reject and replan | No | — | CORE packs; K validates via `exec` result and reports partial launches |
| Network graph analysis | Adjacency (`scan`), root, ports | `scan` probe | Paths, backdoor routes, reachability | No | Some | Yes | Topology changes only | None | No | Darknet excluded from `scan` (S) | P collects edges; CORE owns the graph |
| Purchased server investment | Cost, limits, money | `cloud.getServerCost` 0.25, `purchaseServer` 2.25, `upgradeServer` 0.25 | ROI vs worker capacity, timing | No | No | Yes | On money milestones | None | Cost formula yes | Funds only | CORE decides; A purchases under budget and idempotency key |
| Hacknet investment | Node stats, upgrade costs | `hacknet.*` 0.50 each | ROI ordering | Some (avoid many 0.5 calls by modelling costs) | No | Yes | On money milestones | None | Yes | Hacknet servers: BN9/SF9 | CORE orders; A buys in bounded batches |
| Hash expenditure | Hashes, capacity, upgrade costs | `numHashes`, `hashCost`, `spendHashes` 0.50 | Which upgrade, when | No | No | Yes | Before capacity is reached | Seconds | Yes | BN9/SF9 | A on threshold, or PA when hash rate is high |
| Financial planning | Money, income sources, commitments | Money via player probe; `getMoneySources` 1.00 | Budgets across modules, reserves | No | No | **Yes** | 5–30 s | None | No | — | CORE only |
| Stock market | Prices, forecasts (4S), positions | `stock.*` 2.00–2.50 each; `nextUpdate` 0 | Strategy, risk, ledger | No | Some | Yes | Every 6 s market tick | Must act within the tick; desktop round trip is ms, fine | Partly | WSE/TIX, 4S, SF8 for shorts/orders | PA in-game tick agent executing a CORE-authored policy with budget; CORE sets policy and keeps the ledger |
| Coding contract solving | Contract files (`ls` 0.20), type, data | `getData` 5, `getContractType` 5, `attempt` 10 | Solvers | **Yes** (no in-game solver code; avoid `getContract` 15) | Yes | **Yes** | On discovery | None | Solver set per version | Attempts are limited and failure can destroy the contract | P finds; A reads (6.6 GB); CORE solves; A attempts (11.6 GB) only with verified answer |
| Player training | Skills, money, location | Singularity work calls (×16 cost without SF4) | Which skill, where, how long | No | No | Yes | On completion / every few minutes | None | Partly | BN4/SF4 | CORE plans; A issues; never resident |
| Faction progression | Factions, invitations, rep, favor | `getPlayer` 0.50; Singularity calls | Order of factions and work | No | No | Yes | Minutes | None | Rep formulas | SF4 for automation | CORE; A when SF4 available, otherwise advisory to the player |
| Augmentation acquisition | Owned/queued augs, prices, prerequisites | Singularity purchase (80 GB w/o SF4) | Purchase order, NFG loop, install timing | No | Some | **Yes** | Before install | None | Price formula | SF4 to automate; install is a reset | CORE plans; A purchases; install requires explicit user authorisation |
| Gang optimisation | Members, tasks, equipment, territory | `gang.*` 1–4 each; `nextUpdate` 0 | Task assignment, ascension, warfare timing | Some (avoid `getAscensionResult`/estimators) | Some | Yes | Each gang update (`gang.nextUpdate`, 0 GB) | Seconds | Yes (`formulas.gang` 0 GB) | BN2/SF2, gang membership | PA once established (cheap tick loop); CORE sets policy |
| Corporation optimisation | Divisions, offices, warehouses, products, materials | `corporation.*` 10 read / 20 action each | Production chains, pricing, staffing | **Yes** (each avoided read is 10 GB) | **Yes** | **Yes** | Each corporation state change (`corporation.nextUpdate`, 0 GB) | Seconds | Strict | BN3/SF3, sub-unlocks | CORE plans; A per state-change batch; avoid resident corp scripts unless RAM is abundant |
| Bladeburner strategy | Rank, stamina, chances, counts, chaos | `bladeburner.*` 4 each; `nextUpdate` 0 | Action/skill/city choice | Some | Some | Yes | Per action completion | Seconds | Yes (`formulas.bladeburner`) | BN6/7 or SF6/7, membership | PA once affordable (action loop); CORE policy |
| Sleeve allocation | Sleeve state, tasks, augs | `sleeve.*` 4 each | Task assignment | No | No | Yes | Minutes | None | No | BN10 or **active** SF10 (corrected, review §3) | CORE; A applies assignments |
| Stanek optimisation | Gift size, fragments, placements | `giftWidth/Height` 0.4, `placeFragment` 5, `chargeFragment` 0.4 | Layout search | **Yes** (avoid `canPlaceFragment`, `activeFragments` 5) | **Yes** | **Yes** | After install / layout change | None | Strict (geometry, fragment defs) | Stanek's Gift installed; destructive layout changes need authorisation | CORE solves layout; A places; W charges |
| IPvGO | Board state, legal moves | `go.getBoardState` 4, `makeMove` 4 | Search/evaluation | **Yes** (analysis 8–16 GB each) | **Yes** | **Yes** | Per move | Opponent move wait; ms round trip fine | Strict (rules) | Cheats: SF14.2 / second BN14 run | CORE plays; A or PA relays moves; never use cheat namespace without explicit opt-in |
| Grafting | Graftable augs, price, time | `grafting.*` 3.75–7.5 | Compare graft vs buy | No | No | Yes | Rare | None | Partly | BN10/active SF10, New Tokyo | CORE; A starts graft with authorisation (occupies player focus) |
| Darknet | Darknet servers via `dnet.probe`, sessions, passwords | `dnet.*` 0.05–12; `exec` needs direct connection or backdoor on darknet hosts (S) | Puzzle solving, routing | Some | Yes | Yes | Mutations (`nextMutation`) | Servers move; plans go stale fast | Strict and volatile | Darkscape/TOR prerequisites | Separate module: in-game agents placed **on** darknet hosts, CORE solves; do not use RFA `getAllServers` to discover darknet hosts |

## 3. Observations

1. The systems where offloading meaningfully lowers in-game RAM are coding contracts, corporation,
   IPvGO and Stanek. For hacking, the saving is mostly CPU and quality, not RAM, once Formulas.exe is
   owned (formulas are free).
2. The systems that benefit from a **persistent** in-game agent are those with a game tick that must be
   met and several charged calls per tick: stock market, gang, Bladeburner, and high hash rates. For all
   of them the agent executes a desktop-authored policy with explicit budgets; it does not strategise.
3. Latency between desktop and runtime is milliseconds over loopback (prototype: 1–9 ms), far below
   every game tick above. Latency is not a practical limitation for any system; **availability** of the
   desktop is (see review §13).
