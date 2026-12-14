# Runtime responsibility allocation matrix

Status: proposed allocation for review, 2026-12-14. Part of the
[runtime boundary review](RUNTIME_BOUNDARY_REVIEW.md). Not an accepted decision.

Baseline: Bitburner v3.0.2. RAM figures are incremental GB per thread on top of the 1.60 GB base unless
a total is stated. Execution environments:

| Code | Environment |
|---|---|
| **K** | Persistent in-game kernel (recommended profile: `exec` + zero-cost APIs, 2.90 GB; see review §6) |
| **P** | Temporary in-game probe (read-only, exits after one report) |
| **A** | Temporary in-game agent (performs a discrete management action, then exits) |
| **PA** | Persistent in-game agent (long-running specialist, only where continuous access pays for itself) |
| **W** | In-game execution worker |
| **CORE** | External computational core (desktop) |
| **SVC** | External application services (desktop: comms, Remote API, storage, configuration, scheduling, lifecycle) |
| **RFA** | Official Remote API, driven by SVC; 0 in-game RAM, available only while the player has it connected |

Validation status: **L** live-measured in 3.0.2 (this review or the communication prototype), **S**
source-verified at v3.0.2, **C** calculated from L/S values, **A** engineering assumption, not yet tested.

## Matrix

| Responsibility | Recommended | Alternative | Reason | APIs | RAM implications | Dependencies | Status |
|---|---|---|---|---|---|---|---|
| Runtime authentication | K (HMAC via Web Crypto) + SVC (key issue, verification) | — | Only an in-game script can prove it runs in this game's script context; Web Crypto is free | `ns.read` (pairing file), `crypto.subtle` | 0 | Pairing file delivered by RFA | L (prototype) |
| Connection lifecycle (connect, backoff, stop) | K | — | The socket must originate in-game; the desktop cannot open it | `WebSocket`, `ns.asleep` | 0 | Auth | L |
| Heartbeats | K ↔ SVC | — | Liveness of the script instance, independent of telemetry | — | 0 | Connection | L |
| Game identification (version, platform, commit) | K | RFA `getDefinitionFile` (indirect) | `ui.getGameInfo` is free and exact | `ui.getGameInfo` | 0 | — | L |
| Progression identification (BitNode, resets, SF levels, augs, options) | P (`getResetInfo`) once per kernel start and on demand | Elastic K (+1.00 GB) at high RAM | Every reset kills all scripts, so a new kernel instance is the reset signal; the probe only labels it | `getResetInfo` | 2.60 GB probe, transient | Kernel start | L (RAM), S (reset kills scripts) |
| Capability discovery | CORE (versioned descriptors) + P (evidence) | — | Predicates are data; evidence is cheap and mostly zero-cost | see review §10 | 0–2.60 GB per probe | Progression probe, program probe | S/A |
| API availability detection | CORE descriptors keyed by game version; K reports version | P using `getFunctionRamCost` (0 GB) | Availability is a property of the release, not of the save | `getFunctionRamCost` | 0 | Game identification | S |
| Network discovery (ordinary servers) | P (BFS `scan`) | — | `scan` is the only legitimate in-game adjacency source; RFA lists names but not edges | `scan` + per-host getters | 2.15 GB probe | Rooted inventory | L |
| Root access management | A (port openers + `nuke`), decided by CORE | — | Mutating; must run in-game; trivial decision | `brutessh` … `nuke`, `fileExists` | 2.00 GB agent | Program inventory | L (RAM, fresh save) |
| Root status inventory | RFA `getAllServers` (`hasAdminRights`, `purchasedByPlayer`) | P (`hasRootAccess`) | 0 in-game RAM; restrict use to hosts already discovered in-game (review §15) | RFA | 0 | RFA connected | L |
| Server information collection | P (cheap getters, 0.05–0.10 each) | P `getServer` (2.00) | `getServer` (2.00 GB) costs as much as twenty 0.10 GB getters; only fetch what a module needs | per-field getters | 1.70–2.30 GB typical | Discovery | L |
| Resource inventory (max/used RAM per host) | P on change + K exec feedback | K with `getServerMaxRam`/`getServerUsedRam` (+0.10 GB) | Free RAM changes constantly; `exec` returning 0 is the authoritative admission signal anyway | `getServerMaxRam`, `getServerUsedRam` | 0.10 GB if in K | Discovery | L |
| RAM measurement (script cost) | RFA `calculateRam` at deployment | P `getScriptRam` (1.70 GB) | Game-native, identical to `mem`, 0 in-game RAM; re-measure on file or SF4-level change | RFA | 0 | Deployment | L |
| RAM reservation | SVC (planning reservations) + K (in-flight launch bookkeeping) | — | Desktop reservations are advisory; the game's own check at `exec` is final | `exec` return value | 0 | Resource inventory | L (admission), S |
| Resource optimisation (placement, packing) | CORE | — | Pure computation over inventory; no RAM benefit in-game | — | 0 | Inventory | A |
| Process ownership | K (launch registry: job id → pid, host, file, args) + SVC (durable record) | — | Ownership is created at launch; PIDs are not durable (E10) | `exec` | 0 | Launch | L |
| Worker deployment (files on hosts) | RFA `pushFile` | A `scp` (2.20 GB) when RFA is offline | 24 ms for 42 files, 0 in-game RAM; deploy only to rooted hosts | RFA / `scp` | 0 / 2.20 GB | Root status | L |
| Worker launch | K (`exec`, local and remote) | A dispatcher (2.90 GB) if K is a non-launching variant | Remote capacity dominates a fresh save (100 of 108 GB); `exec` alone covers home and remote | `exec` | 1.30 GB in K | Deployment, plan | L |
| Worker termination | A reaper (`kill`, 2.10 GB) on demand | Elastic K (+0.50 GB) | Termination is rare if workers are finite; avoid permanent 0.50 GB | `kill` | 2.10 GB transient | Ownership | L |
| Worker reconciliation | K (completion messages, exec PIDs) + P (`ps`/`getRunningScript`) after restart | — | Normal path is message-driven; full inventory only on kernel start or doubt | `ps`, `getRunningScript` | 2.10 GB probe | Ownership | L |
| Scheduling (what and when) | CORE | — | Strategy and optimisation belong to the desktop | — | 0 | Inventory, capability | A |
| Time-sensitive execution (batch landing) | K launches whole batch at once; W uses `additionalMsec` | K converts landing times with `get*Time` (+0.15 GB) | E8: ≤ 1.2 ms spread with simultaneous launch; no persistent local scheduler needed in a foreground or Steam window | `hack`/`grow`/`weaken` options | 0–0.15 GB | Plan, timing inputs | L (foreground), S (Steam no throttling) |
| Module activation | CORE decides, SVC records, K/A act | — | Modules are logical desktop services; activation rarely needs a persistent script | — | 0 | Capability | A |
| Module suspension | CORE/SVC; K stops issuing new work and lets finite work drain | — | Draining beats killing for HGW; spending stops immediately | — | 0 | Ownership | A |
| Configuration management | SVC | — | User data; never stored in the save beyond what the runtime needs | — | 0 | — | A |
| Strategic planning | CORE | — | Desktop is authoritative for strategy | — | 0 | Telemetry | — |
| Decision explanations | CORE (structured reasons) | — | Explanations come from the engine that decided | — | 0 | Planning | — |
| Historical statistics | SVC (storage) | — | No persistent in-game storage beyond small files | — | 0 | Telemetry | — |
| Income accounting | K (`ns.self().onlineMoneyMade` + worker result messages) + P `getMoneySources` (2.60 GB) occasionally | — | Children launched by a live parent transfer earnings to it on exit (S); transient dispatchers lose that attribution | `self`, port messages | 0 / 2.60 GB | K is the launching parent | S/A |
| Error handling | K (local, structured codes) + SVC (policy, user surface) | — | The runtime reports; the desktop decides retries | — | 0 | — | L (prototype) |
| Disconnect recovery | K (bounded backoff, finish authorised plans, no new work) + SVC (reconcile) | — | See review §13 | — | 0 | Plans with expiry | L (prototype), A |
| Game restart recovery | Game restores non-temporary K; SVC re-authenticates and reconciles | Opt-in autoexec bootstrap | E10: saved scripts restored with new PIDs; RFA auto-reconnects | — | 0 | Non-temporary kernel | L |
| Progression reset recovery | Player runs the kernel (manual); SF4 `installAugmentations(cbScript)` where available | — | Autoexec runs only on game load, not after an install (S) | `singularity.*` (scaled RAM) | 0 / SF4-dependent | Onboarding UX | S |
| Runtime updates | SVC deploys via RFA, K restarts by handoff | — | Restored scripts keep their old RAM allocation but load the new code (S) | RFA | 0 | Version check | S/A |
| In-game status presentation | Optional K-side tail render or separate 1.60 GB panel script | — | `ui.*`, `printRaw` and `globalThis.React` are 0 GB; failure isolation favours a separate script when RAM allows | `ui.renderTail`, `printRaw` | 0 / 1.60 GB | Cached state | S |
| Market tick handling (when enabled) | PA stock agent (2 GB-class calls) | A per tick | 6-second tick and several 2.0–2.5 GB calls make relaunching wasteful once affordable | `stock.*`, `nextUpdate` | module-specific | 4S/TIX access | S/A |
| Coding contract submission | A | — | Discovery in-game, solving externally, attempt in-game | `codingcontract.*` | 10–15 GB agent | RAM headroom | S |

## Notes on the matrix

1. "0 GB" means no incremental Netscript RAM; it does not mean no CPU cost.
2. Everything assigned to RFA has a fallback in-game path because the Remote API is optional for the
   player and may be offline (no auto-reconnect after a desktop restart when the reconnection delay is 0).
3. "Elastic K" refers to growing the kernel's allocation with `ns.ramOverride()` before first use of an
   additional function (E3). It is proposed as an owner decision, not assumed.
