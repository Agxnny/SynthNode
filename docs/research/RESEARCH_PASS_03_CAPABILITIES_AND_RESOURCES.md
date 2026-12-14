# Research pass 03 — capability discovery and resource management

Date: 2026-12-15. Status: source findings and proposed architecture; not accepted production specification. Baseline Bitburner v3.0.2. Prior live evidence: [communication prototype](COMMUNICATION_FEASIBILITY_PROTOTYPE.md), including Windows Steam and locally built browser. [API inventory](BITBURNER_API_INVENTORY.md) supplies costs. No new live experiments run in this pass.

## 1. Source findings

Pinned upstream sources:
- [Core API handlers](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions.ts)
- [Worker creation and startup](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptWorker.ts)
- [Port implementation](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptPort.ts)
- [Public declarations](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/ScriptEditor/NetscriptDefinitions.d.ts)
- [RAM cost tree](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/Netscript/RamCostGenerator.ts)
- [Cloud](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions/Cloud.ts), [Stock](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions/StockMarket.ts), [Corporation](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions/Corporation.ts), [Bladeburner](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions/Bladeburner.ts).

| Finding | Consequence |
|---|---|
| getResetInfo returns current node, reset timestamps, active SF levels, owned augmentation levels and BitNode options | Single 2.60 GB standalone probe supplies most progression facts, including overrides; serialize Maps explicitly, not plain JSON.stringify |
| getPlayer returns money, skills, multipliers, jobs, factions, karma and other player state | A 2.10 GB standalone probe can replace several individual player calls; not current work or every unlock |
| getFunctionRamCost accepts dotted names without ns. prefix, and baseCost; invalid names throw | Free incremental cost query; measures existence in RAM tree, not public support or access |
| getScriptRam returns 0 on missing/invalid script or calculation failure | 0 is unknown/unusable, never a free worker |
| getServerUsedRam can return 0 for absent host | Validate host identity/existence; do not infer empty capacity |
| scan omits Darknet servers | Standard topology graph is not complete Darknet discovery; separate capability-specific module |
| run/exec return PID on success, 0 on launch rejection; game checks file, root and actual RAM | Desktop reservation cannot guarantee launch. Recheck locally; handle failure and partial plans |
| RunOptions.preventDuplicates defaults false; temporary excludes script from saved running scripts | Explicit duplicate prevention where appropriate; unique job IDs still required. Temporary workers recommended for later evaluation |
| ps includes PID, filename, args, threads, temporary; getRunningScript includes actual reserved ramUsage per thread | Use actual running allocation for accounting, not current file cost or dynamicRamUsage |
| PIDs regenerated on game launch | Do not persist PID as durable identity; reconcile with session, args, path and host |
| Parent receives child earnings on completion when still alive | Avoid double counting parent and child cumulative income; use source accounting/observed worker results |
| Ports shared across game; write evicts oldest on overflow, tryWrite returns false without eviction; nextWrite waits for future write; prestige clears ports | Prefer bounded tryWrite retry for critical results; drain before waiting with periodic fallback; no blanket clear |
| Source exposes Settings.AutoexecScript on game load; it launches a temporary script before saved scripts on home when loading is enabled | Candidate opt-in recovery mechanism; not a demonstrated reset hook. Never overwrite user's setting or existing startup behavior |
| Stock hasWseAccount/hasTixApiAccess/has4SData/has4SDataTixApi report distinct flags | Cheap non-mutating probes rather than trial trades |
| Corporation hasCorporation and canCreateCorporation(selfFund) are separate | Distinguish ownership from creation eligibility; office/warehouse unlocks checked separately |
| Bladeburner inBladeburner and gang.inGang are membership probes | False does not establish feature is progression-locked |

## 2. Capability model

Do not enumerate every function on every refresh or infer eligibility by attempting actions. Maintain versioned module descriptors on desktop with allowlisted capability predicates. Runtime collects compact evidence and checks execution preconditions. A capability can be supported but locked, unlocked but unaffordable, authorized but suspended, or unknown. Unknown is never treated as true.

Suggested descriptor: capabilityId, supportedVersions, requiredFacts, predicate, probeId, actionIds, dependencyIds, hostConstraints, costReference, riskClass, freshnessPolicy. Descriptor is trusted bundled data, not arbitrary executable code supplied remotely.

Suggested observation: capabilityId, support (supported/unsupported/unknown), unlock (unlocked/locked/unknown), eligibility (eligible/ineligible/unknown), reasonCodes, evidenceRefs, epoch, observedAt, expiresAt. Desktop adds userEnabled, resourceFit, strategicPriority, health and module lifecycle independently. Keep raw facts separately from interpreted state; preserve reason and evidence when refreshing.

Examples:
- network.root: program inventory plus target open-port requirements; use actual game return values.
- stock.long: TIX access plus valid symbol/funds; 4S and short/order capabilities independent.
- singularity.homeUpgrade: BN4 or active SF4, measured agent RAM, cash and valid upgrade quote.
- corporation.warehouse: corporation ownership + relevant unlock; additional research/city/asset prerequisites evaluated per action.
- formulas.hacking: legitimate Formulas.exe access, valid inputs; external calculations must not reveal restricted state.
- sleeve access: ~~owned SF10 exception cannot always be concluded from active SF map alone~~ Corrected 2026-12-14: the Sleeve API gate in v3.0.2 is BN10 or an active SF10 level (`Sleeve.ts:51-58`); the owned-level check at `Sleeve.ts:30` is unused. The active SF map from getResetInfo is sufficient. Still do not equate active and owned SF universally for other features.

## 3. Probe strategy

| Probe | APIs | Estimated standalone GB | Proposed cadence |
|---|---|---:|---|
| Identity | ui.getGameInfo | 1.60 (0 incremental in kernel) | handshake |
| Progression | getResetInfo | 2.60 | startup, new epoch, on demand |
| Player | getPlayer | 2.10 | 2–5 s early; adapt |
| Program inventory | fileExists | 1.70 | startup, purchases, 15–30 s fallback |
| Ordinary topology | scan, hasRootAccess, getServerMaxRam, getServerUsedRam | 1.95 | startup, topology changes, 10–30 s fallback |
| Host free RAM | getServerMaxRam, getServerUsedRam | 1.70 | before scheduling; 1–5 s monitoring |
| Process reconciliation | ps, getRunningScript | 2.10 | startup/reconnect; selectively 5–15 s |
| Market access | four stock.has* | 1.80 | startup, purchases, 15–30 s fallback |
| Gang/corp/Bladeburner membership | gang.inGang, corporation.hasCorporation, bladeburner.inBladeburner | 1.60 | progression/action events, slow fallback |
| Script cost | getScriptRam, getFunctionRamCost | 1.70 | deployment/version/epoch changes, on demand |

Estimates sum source RAM entries + base, not measured bundle sizes. Probe grouping/cadences are tunable proposals; do not launch all at once. Identity and zero-cost communication remain in kernel. Prefer event-triggered invalidation and bounded refresh; expensive detail requested only by active modules or visible desktop views. Use one home agent at a time initially; queue with deadlines, age, priority and backoff. Stale data is labeled; skip nonessential probes under pressure, but reserve a way to reconcile.

## 4. Resource model

Track per host: identity/type, root, maxRam, usedRam, blocked/otherwise unavailable capacity if applicable, observed owned RAM, unrelated/unknown RAM, pending reservations, user reserve, last observation, available script artifacts and access/session constraints. Standard host free = max(0,maxRam-usedRam). Do not subtract owned RAM again. Darknet blocked RAM may already be included in used RAM; verify before separate accounting.

Admission budget = max(0, reported free - outstanding not-yet-reflected reservations - configured reserve). Reserve control-agent space on home explicitly; permit critical control jobs to consume that reserve, never ordinary workers. Do not count launched allocation both as used and reservation; release reservation on acknowledged launch and reconcile snapshot ordering. Use integer centi-GB accounting for ordinary allocations; game remains final authority for rounding. Threads = floor(allocatable / measured per-thread cost). Do not aggregate fragmented host capacity as though a single script can span it. Allow explicit worker sharding only where semantics permit.

Known process identity: epoch, runtime generation, job ID, expected path/hash, host, PID, args and threads. PID/path alone insufficient. Unrecognized processes are unrelated/unknown, not reclaimable. Reconcile against ps/getRunningScript before cancellation. Never killall or assume directory prefix proves ownership. If user changes deployed files, mark collision and stop automatic overwrite.

Example: two hosts each 2 GB free cannot run one 3 GB agent despite 4 GB aggregate. A 1.75 GB worker can run once per host. If host reports 8 GB free and 2 GB pending and 1 GB reserved, ordinary admission is 5 GB, not 8 GB. Unknown/stale hosts excluded from new expensive work until refreshed.

## 5. Bootstrap trade-offs

Measured prototype baseline: fresh home 8 GB; local-launch kernel 2.60; telemetry agent 1.85; reset agent 2.60. Proposed worker 1.70 hack, 1.75 grow/weaken. Candidate remote dispatch agent base + exec 1.30 = 2.90 GB; with scp 3.50 GB. Persistent local+remote launch kernel 3.90 GB before other charged references.

| Candidate concurrent configuration | Estimated used GB | Free GB |
|---|---:|---:|
| Local kernel only (measured) | 2.60 | 5.40 |
| Local kernel + reset probe (calculated from measured) | 5.20 | 2.80 |
| Local kernel + prototype telemetry (measured peak) | 4.45 | 3.55 |
| Local kernel + two grow/weaken threads | 6.10 | 1.90 |
| Local kernel + two grow/weaken threads + reset probe | 8.70 | infeasible |
| Local kernel + one grow/weaken + remote dispatch with scp | 7.85 | 0.15 |
| Local kernel + two grow/weaken + remote dispatch with scp | 9.60 | infeasible |
| Persistent run+exec kernel + one grow/weaken | 5.65 | 2.35 |

Review note 2026-12-14 ([runtime boundary review](RUNTIME_BOUNDARY_REVIEW.md)): `exec` alone launches on home as well as remote hosts, so a remote-capable kernel costs 2.90 GB (measured), not 3.90; and the official Remote API `pushFile` can deploy workers to any host at 0 in-game RAM, so `scp` is a fallback. A fresh save also has 100 GB of 0-port remote RAM rootable with the starting NUKE.exe. The table above is unchanged; the conclusions below are challenged there (proposal D1).

Consequences: a 2.60 GB kernel is not enough by itself to launch on remote hosts. Early game must deliberately create dispatch windows and use rooted remote capacity to free home. Separate scp and exec agents or predeploy via official Remote API where validated; remote exec still needs 2.90 GB on its execution host. Alternative persistent run+exec kernel simplifies dispatch but reduces available worker capacity by 1.30 GB. Recommend modular local-launch kernel plus transient remote dispatch initially, compare real throughput against combined launcher before acceptance. No fixed universal RAM percentages; reserve based on next critical job, host constraints and progress stage. Avoid starving control loop with long workers; let safe finite work drain instead of unnecessary killing.

## 6. Scheduler architecture

Desktop owns priorities, optimization, module dependencies and reservations; runtime owns immediate admission and dispatch validation. One local dispatch authority per game session, serializing conflicting launches and mutations. Plans contain epoch, plan ID, expiry, operation IDs, expected artifact/version, allowed host, threads, resource bounds and action-specific preconditions. No generic function invocation. Validate on arrival and again before launch; actual game return is authoritative. Report accepted/rejected/started/completed/failed/unknown separately. Timeout is not proof of non-execution.

Initial policy: priority queues with aging and bounded concurrency; control/reconciliation first, required probes next, productive work and optional analysis according to desktop policy. Reserve home dispatch headroom dynamically. Use greedy best-fit or largest-first placement as baseline; later benchmark against alternatives. For batch work allocate all required placements and timing windows in planner, validate at dispatch, abort/degrade explicitly on partial launch, then reconcile target. Do not describe multi-host launch as atomic. No unrestricted retries of non-idempotent purchases or resets.

## 7. IPC and lifecycle

Use modern ns.port APIs, bounded structured messages, version/epoch/job ID, single consumer for critical results. Use tryWrite with bounded retry and timeout; never overwrite unread critical results. Port numbers configurable, no claim of exclusive ownership enforced by game. Ignore foreign/malformed envelopes, avoid consuming unrelated queues by selecting dedicated ports; collisions should surface as errors. Drain pending data, arm nextWrite and use periodic fallback to handle wake races. Keep result sizes bounded; serialize maps and non-finite numbers explicitly. A status panel must not compete for the critical consumer port.

Module states: unsupported, locked, disabled, waiting dependencies, waiting resources, eligible, starting, active, draining, suspended, failed. Keep connection/health separately. Transition only on observable evidence; hysteresis/cooldown prevents thrashing. Modules are desktop logical services, not necessarily persistent scripts. An active module may have zero persistent agent RAM. Dependencies form a validated acyclic graph. Activation does not imply authorization to spend/reset.

## 8. Recovery

On disconnect stop accepting new remote plans; allow only bounded already-authorized safe work under expiry policy. On reconnect reconcile epoch, runtime instance, process ownership, pending operations, facts and reservations before new plans. Same runtime reconnect preserves in-memory state; new runtime does not. On reset discard session-scoped plans and PID identities; retain historical data and user configuration. Never replay uncertain economic or reset actions blindly. Game load autoexec and Singularity reset callbacks are candidates, not proven production recovery mechanisms. Manual startup remains supported. Do not change existing autoexec without explicit consent.

## 9. Validation required

See [experiment matrix](CAPABILITY_RESOURCE_VALIDATION.md). Key unknowns: actual bundle RAM, sustained dispatch throughput from fresh home, result-port contention, scheduler races with player scripts, actual per-module gates, restored workers and autoexec behavior, reliable income accounting, timing under real gameplay. Hosted browser compatibility remains unverified. No production code or accepted architecture changes in this pass.
