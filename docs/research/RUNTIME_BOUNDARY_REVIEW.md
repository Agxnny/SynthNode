# Runtime and desktop responsibility boundaries — independent architecture review

Status: research report and proposals, 2026-12-14. **Nothing in this document is an accepted decision.**
Decision 0002 remains *proposed*; the decisions in §16 are proposals for the project owner.

Baseline: Bitburner **v3.0.2** (tag `v3.0.2`, commit 5b36fe2), still the newest release tag on
2026-12-14. Source links point at that tag.

Supporting documents:

- [Responsibility allocation matrix](RUNTIME_RESPONSIBILITY_MATRIX.md) (§4)
- [Per-system computational offloading review](COMPUTATIONAL_OFFLOADING_REVIEW.md) (§8)
- [Experimental methods and results](RUNTIME_BOUNDARY_EXPERIMENTS.md) (§14), code in
  [`prototypes/runtime-boundary-experiments/`](../../prototypes/runtime-boundary-experiments/README.md)

Evidence labels used throughout: **[L]** live-measured in the 3.0.2 game (this review's experiments E1–E10
or the earlier communication prototype), **[S]** read in the v3.0.2 source, **[C]** calculated from L/S
values, **[A]** engineering assumption, **[D]** external documentation.

---

## 1. Executive summary

The existing research is accurate on facts it states: all 552 RAM entries in the API inventory match the
v3.0.2 cost tree, and the communication prototype's RAM, port and lifecycle findings reproduce. Its main
weakness is an **unexamined assumption about launching**, which shaped the runtime proposal.

Most significant findings:

1. **A kernel that launches both locally and remotely costs 2.90 GB, not 3.90 GB.** `ns.exec(script,
   "home", …)` launches locally, so a remote-capable kernel needs only `exec` (1.30 GB), not `run` +
   `exec`. [L: E1, `mem` breakdown "1.60 base + 1.30 exec"]
2. **On a fresh save, remote RAM dominates from the first minute.** Rooting the seven 0-port servers with
   the starting NUKE.exe gives 100 GB of remote RAM next to an 8 GB home (108 GB total). [L: E2] A
   kernel that cannot reach that capacity directly (the 2.60 GB `run`-only kernel) must keep a 2.90 GB
   dispatch window free on home for every remote launch. The 0.30 GB saved is less than a fifth of one
   worker thread; the capacity at stake is about 56 weaken threads.
3. **The official Remote API can take over deployment, RAM measurement and root inventory at 0 in-game
   RAM** while connected: `pushFile` writes to any server (no `scp`, no root check), `calculateRam` equals
   `mem`, `getAllServers` reports `hasAdminRights` for every host. It also auto-connects 2 s after the game
   loads when an address is configured. [L: E9; S: `RemoteFileAPI/MessageHandlers.ts`, `index.tsx:37`]
4. **`ns.ramOverride()` is a supported, game-enforced way to grow a running script's allocation.** A kernel
   can start small and grow before first use of a function; the game kills it with a modal error if it
   ever calls a function it has not paid for, and never refunds a function once used. [L: E3] This
   enables an elastic kernel but carries UX and policy risk (decision D4).
5. **Batch timing does not need a persistent local scheduler.** Launching all four HWGW jobs at the same
   instant with `additionalMsec` landed them within 1.2 ms of each other and in order, 50 ms apart. [L: E8]
   Hidden browser tabs throttle timers [D]; the Steam build disables background throttling
   [S: `electron/gameWindow.js:36`].
6. **Ports lose bursts even with an attentive consumer.** 58 workers writing in the same tick to a port of
   capacity 50 lost 8 messages although the consumer started draining immediately; bounded `tryWrite`
   retry lost none, even with a consumer busy for 3 s. Capacity is a player setting. [L: E2, E5]
7. **A probe's message arrives before its RAM is released.** In 30 of 30 probe runs the probe was still
   alive when its report was read; reusing the RAM at once failed. [L: E7]
8. **Game reload restores the kernel; prestige does not.** Non-temporary scripts restart on load with new
   PIDs and `parent` reset; autoexec runs first, but only on load, not after installing augmentations.
   [L: E10; S: `NetscriptWorker.ts:183-262`]
9. **Several things the research priced as agents are free in the kernel**: membership flags
   (`inGang`, `inBladeburner`, `hasCorporation`), `ns.self()` (own allocation and income, including
   children's earnings transferred on exit), all `formulas.*` (gated by Formulas.exe), tail/React UI.
   [L: E1 for three; S for the rest]
10. **One factual correction**: the Sleeve API gate is BitNode 10 or an **active** SF10 level, not an
    owned one (§3). The "owned vs active" exception recorded in research pass 03 applies to dead code.

Recommended direction (proposals, §6 and §16): a **2.90 GB exec-only persistent kernel** that owns
communication, authentication, launch bookkeeping and plan admission; **transient probes and agents**
for everything else; **Remote API** for deployment and RAM measurement; **desktop-authored complete
plans** with game-side validation at launch; **promotion to persistent agents** only for tick-driven
modules once RAM is abundant; and an optional, owner-approved elastic or relocated kernel profile later.

---

## 2. Review of existing research

| Document | Assessment |
|---|---|
| [RESEARCH_PASS_01](RESEARCH_PASS_01.md) | Hypotheses only, correctly labelled. The "kernel ≤ 2.5 GB" target was disproved by the prototype (floor 2.60 for `run`). Its "≥ 3 GB for workers on 8 GB" framing omits the 100 GB of remote capacity available at once. |
| [COMMUNICATION_FEASIBILITY_PROTOTYPE](COMMUNICATION_FEASIBILITY_PROTOTYPE.md) | Sound methodology and evidence; reproduced. Unresolved question 3 (reload restoration) is answered here [L: E10]. The statement that the Remote API "needed a manual reconnect" is true after a desktop restart mid-session, but the game also auto-connects on load [S]. Recommendation 2's choice between 2.60 and 1.60 GB missed the 2.90 GB exec-only option. |
| [BITBURNER_API_INVENTORY](BITBURNER_API_INVENTORY.md) and [api-v3.0.2/](api-v3.0.2/) | All 552 entries and costs match `RamCostGenerator.ts` (scripted comparison, §3). Gate labels are conservative as stated; one is wrong (sleeve). Labels classify `ramOverride` and `dynamicImport` as "X — excluded", grouping two documented resource-control APIs with easter eggs; that is a policy choice, not a fact, and deserves an explicit decision (D4). |
| [BITBURNER_API_CAPABILITY_REVIEW](BITBURNER_API_CAPABILITY_REVIEW.md) | Accurate on costs. Membership probes and formulas being free in the kernel is implied but not used. Sleeve row inherits the gate error. |
| [RESEARCH_PASS_03](RESEARCH_PASS_03_CAPABILITIES_AND_RESOURCES.md) | Source findings verified (getResetInfo contents, getScriptRam 0 sentinel, run/exec PID 0, preventDuplicates, temporary, PIDs regenerate, child earnings, port eviction, nextWrite, autoexec). Bootstrap trade-offs (§5) compare only `run`, `run+exec` and transient dispatch, so the exec-only kernel and Remote API deployment are missing; the "persistent local+remote launch kernel 3.90 GB" is the costliest way to get that capability. Scheduler and recovery sections are sound and largely adopted here. |
| [CAPABILITY_RESOURCE_VALIDATION](CAPABILITY_RESOURCE_VALIDATION.md) | Good experiment list. This review addressed, fully or partly, 10 of its 19 rows: fresh 8 GB boot (RAM only), map serialisation (ports), remote dispatch (exec-only; no 8/16/32 GB comparison), external player race, partial launch, ownership (PIDs, args), port overflow, wake behaviour, game load, scale (up to 58 workers only). |
| Prototype code (`prototypes/communication-feasibility/`) | Correct and careful (no stray sockets, bounded retries, identifier hygiene). Uses JSON strings on ports where structured clone would do; uses deprecated `ns.writePort` in agents (already recorded). Its result port uses `write`, which silently evicts under bursts (E2). |

---

## 3. Identified inaccuracies and omissions

Type: **F** objectively verifiable factual error (corrected in place where noted), **O** omission,
**C** architectural conclusion not supported by the evidence (not changed; proposed in §16).

| # | Claim / gap | Where | Finding and evidence | Type | Action |
|---|---|---|---|---|---|
| 1 | Sleeve API requires "BN10 or **owned** SF10"; "owned SF10 exception cannot always be concluded from active SF map" | `api-v3.0.2/sleeve.md`, capability review, pass 03 §2, validation matrix | The Sleeve API uses `canAccessBitNodeFeature(10)` = `bitNodeN === 10 \|\| activeSourceFileLvl(10) > 0` [S: `NetscriptFunctions/Sleeve.ts:51-58`, `BitNode/BitNodeUtils.ts:17-19`]. The exported owned-level check at `Sleeve.ts:30` is not referenced anywhere in the source tree. `getResetInfo().ownedSF` (active levels) is sufficient. | F | Corrected in the four documents with a dated note |
| 2 | Remote-capable persistent kernel = run + exec = 3.90 GB | pass 03 §5 | `exec` alone launches on home and remote hosts; 2.90 GB [L: E1, E2] | C | Note added to pass 03; proposal D1 |
| 3 | Remote dispatch needs `scp` (3.50 GB agent) | pass 03 §5 | Remote API `pushFile` deploys to any server at 0 in-game RAM [L: E9]; `scp` (2.20 GB agent) only as fallback | O | Note added to pass 03; proposal D2 |
| 4 | Fresh-game budget framed around the 8 GB home | pass 01, pass 03 §5, prototype §6 | 100 GB of 0-port remote RAM is rootable with the starting NUKE.exe [L: E2] | O | Covered here (§5, §7) |
| 5 | Remote API needs manual Connect after restart | prototype §4, §5 | True after a desktop restart within a session (reconnection delay 0). On game load the game connects automatically if address/port are set [S: `index.tsx:37`; L: E10] | O | Clarifying note in prototype report |
| 6 | Whether saved scripts restore on reload is unknown | prototype §11 Q3 | Non-temporary scripts restore with new PIDs and `parent` 0; temporary do not; autoexec runs first as temporary [L: E10] | O (answered) | Note in prototype report |
| 7 | Autoexec is a "candidate recovery mechanism" | pass 03 §1, §8 | It runs only in `loadAllRunningScripts` (game load) [S: `NetscriptWorker.ts:183-262`]. It cannot restart the runtime after an augmentation install or BitNode change; only Singularity `installAugmentations(cbScript)`/`softReset(cbScript)` can [S: `NetscriptFunctions/Singularity.ts:194-215`] | O | Covered §12 |
| 8 | Ports need JSON and explicit Map serialisation | pass 03 §1, §7; prototype code | Port payloads are `structuredClone`d; Map, Infinity and BigInt survive; functions are rejected [L: E5; S: `NetscriptPort.ts`]. Explicit serialisation is needed only for the WebSocket | O | Covered §11 |
| 9 | Port capacity treated as fixed | pass 03 §7 | Capacity is the player setting *Netscript port size* (`Settings.MaxPortCapacity`, default 50) [S: `Settings.ts:41`; L: UI] | O | Covered §11 |
| 10 | Membership probes as standalone 1.60 GB probes | pass 03 §3 | `gang.inGang`, `bladeburner.inBladeburner`, `corporation.hasCorporation` cost 0 GB and can live in the kernel [L: E1] | O | Covered §10 |
| 11 | Static RAM per identifier could mis-charge namespaced names | general concern | In v3.0.2 every leaf name that appears in more than one namespace has the same cost in each, so leaf-name resolution in `RamCalculations.ts` never under- or over-charges a namespaced call [S: scripted comparison of all 552 leaves]. Identifier hygiene still matters: `connect` (32 GB), `attempt` (10), `travel`/`getTask` (4), `share` (2.4), `run`, `exec`, `kill`, `rm`, `ps`, `ls`, `scan`, `probe`, `hack`, `grow` are charged even as property names | O | Covered §6 |
| 12 | Formulas as external "validation oracle" only | capability review | All `formulas.*` cost 0 GB [S]; there is no RAM reason to replicate them externally, but there is a progression question if they are replicated before Formulas.exe (D9) | O | Covered §8, §15 |
| 13 | Parent receives child earnings | pass 03 §1 | Verified [S: `NetscriptWorker.ts:158-163`]. Consequence not drawn: if the kernel itself launches workers, `ns.self().onlineMoneyMade` (0 GB) accumulates their income as they exit; transient dispatchers lose this attribution | O | Covered §9 |
| 14 | getAllServers as a topology source | capability review ("server bulk methods") | It returns 71 hosts on a fresh save versus 70 reachable by `scan`, with no adjacency, and includes hosts the player has not discovered [L: E9] | O | Policy D8 |
| 15 | Dynamic RAM violation behaviour | general | The kill is accompanied by a modal *RUNTIME ERROR* dialog shown to the player [L: E3, E4]; any design using overrides must make violation impossible by construction | O | Covered §6, §13 |
| 16 | Augmentation install keeps remote state | implicit | `prestigeAugmentation` clears the whole server list and re-adds only home [S: `Prestige.ts:75`, `Server/AllServers.ts:136-138`]; any runtime component placed on another host (including purchased servers) is lost on install | O | Covered §7 |

No incorrect RAM numbers, removed functions or deprecated functions (other than the already recorded
`ns.writePort`) were found in the existing research.

---

## 4. Responsibility allocation matrix

The full matrix (35 responsibilities × environment, alternative, reason, APIs, RAM, dependencies,
validation status) is in [RUNTIME_RESPONSIBILITY_MATRIX.md](RUNTIME_RESPONSIBILITY_MATRIX.md). Summary:

| Environment | Responsibilities |
|---|---|
| Persistent kernel (2.90 GB) | Authentication, connection lifecycle, heartbeats, game identification, launch of all workers/probes/agents (`exec`), in-flight launch registry and ownership records, plan admission at launch, local error reporting, membership flags, own income (`self`), bounded disconnected behaviour |
| Temporary probes | Progression (2.60), player (2.10), topology (2.15), processes (2.10), programs (1.70), market access (1.80), money sources (2.60), server detail (0.10–2.00 incremental) |
| Temporary agents | Rooting (2.00), termination/reaping (2.10), purchases and upgrades, Singularity actions, contract read/attempt, `scp` fallback (2.20), dispatch only if the kernel cannot `exec` |
| Persistent agents | Only tick-driven modules once affordable: stock tick, gang, Bladeburner, high-rate hash spending; optionally the status panel |
| Workers | Single-purpose HGW (1.70/1.75), share, charge (Stanek), contract-free actions; finite lifetime; report through ports |
| External core | Target selection, batch planning, packing, investment, budgets, all module strategy, capability predicates, explanations |
| External services | Remote API deployment/measurement/root inventory, pairing, storage/history, configuration, scheduling of probes, lifecycle and reconciliation, UI |

---

## 5. Comparison of alternative runtime architectures

Fresh save, 8 GB home, 100 GB remote rooted RAM, weaken worker 1.75 GB, largest routine probe 2.60 GB.
All RAM values are [L] for components and [C] for combinations.

| | A — local-launch kernel + transient dispatcher | B — combined run+exec kernel | C — exec-only kernel | D — comms kernel + separate executor | E — adaptive profiles | F — relocated kernel (new) | G — elastic kernel (new) |
|---|---|---|---|---|---|---|---|
| Persistent RAM | 2.60 | 3.90 | **2.90** | 1.60 + 2.90 = 4.50 (home 1.60 if executor remote) | 2.90 → grows by profile | 0 on home (2.90 on a rooted host) | 1.60–2.90 start, grows |
| Peak on home | 2.60 + 2.90 dispatch or + 2.60 probe; both = 8.10 (impossible) | 3.90 + 2.60 = 6.50 | 2.90 + 2.60 = 5.50 | 4.50 + 2.60 = 7.10 | as C | probes only | allocation never shrinks |
| Home worker threads while keeping one probe window | 1 (must also keep 2.90 for dispatch) | 0 | 1 | 0 | 1 | up to 3 | 1 |
| Remote dispatch | Only through a 2.90 GB agent on home | Direct | Direct | Through executor | Direct | Direct (exec to home works) | Direct |
| Fresh-game viability | Yes, but dispatch competes with probes for home | Poor (home nearly full) | **Yes** | Weak | Yes | Needs one bootstrap launch; lost on every augmentation install | Yes, if growth always precedes use |
| Management overhead | Highest: an agent per remote launch batch | Low | Low | Medium (port protocol between two persistent scripts) | Medium | Low | Low, plus allocation bookkeeping |
| Communication complexity | Agents + correlation | Low | Low | Two persistent endpoints | As C | As C | As C |
| Responsiveness | Launch latency + agent start (~1–8 ms) [L] | Immediate | Immediate | Port hop (sub-ms) | Immediate | Immediate | Immediate |
| Failure recovery | Dispatch stalls when home is full (starvation) | Simple | Simple | Executor crash isolated from comms | Simple | Host loss on install/deletion | A missed growth step kills the kernel with a modal error |
| Scheduling accuracy | Agent start adds ms jitter | Good | Good (E8) | Good | Good | Good | Good |
| Implementation complexity | High | Low | **Low** | Medium | Medium | Low–medium | Medium |
| Maintainability | Many moving parts | Simple | Simple | Two kernels to version | Profiles must be tested | Simple | Needs strict discipline |
| Scalability (many hosts/workers) | Agent churn | Good | Good | Good | Good | Good | Good |
| Starvation risk | High on 8–16 GB homes | Medium | Low | Medium | Low | Lowest on home | Low |
| Impact on productive gameplay | Lost remote capacity whenever home is busy | −1 home thread | Baseline | −1.60 GB overall | Baseline | Frees home for the player | Baseline |

Observations:

- **B is strictly dominated by C**: anything `run` does, `exec(…, "home")` does.
- **A saves 0.30 GB but couples every remote launch to free home RAM.** Under load (probes, player
  scripts, an agent) remote capacity becomes unreachable exactly when it is needed.
- **D** buys failure isolation for 1.60 GB. The prototype found no failure mode where the comms loop
  needed protection from the launcher; not recommended now.
- **F** is attractive mid-game (home kept free for the player and Singularity agents), but every
  augmentation install deletes non-home servers [S], so it is an optional placement of C, not a base.
- **G** is the most RAM-efficient way to add rarely used kernel capabilities without restarts, but its
  only failure mode is a hard kill with a player-facing dialog. Treat it as an owner decision (D4).

---

## 6. Recommended runtime architecture

**Kernel (persistent, 2.90 GB [L])**, one instance per game session, non-temporary so that the game
restores it on load:

- WebSocket, HMAC authentication, heartbeats, reconnect with bounded backoff (prototype design).
- `ns.exec` for every launch, local and remote; never `run`, `spawn`, `kill`, `ps`.
- Launch registry: job id → {plan id, epoch, host, file, args, threads, pid, launched at}; completion by
  worker messages; PID treated as session-local.
- Plan admission: validates plan id, epoch, expiry, allowlisted script, host, threads; the `exec` result
  is the final RAM admission.
- Zero-cost observations: `ui.getGameInfo`, `self()` (allocation, income), membership flags, port state.
- Result channel: one dedicated port per runtime instance, drained before every wait, plus a periodic
  wake (prototype design); workers use bounded `tryWrite` retry (E2).
- Identifier hygiene enforced by a lint rule and by measuring every build with `calculateRam`.

Optional kernel additions, each justified only by measured need: `getServerMaxRam` + `getServerUsedRam`
(+0.10 GB, continuous free-RAM view; C) and `getHackTime`/`getGrowTime`/`getWeakenTime` (+0.15 GB, local
conversion of landing times when batching; C).

**Probes and agents (transient)** launched by the kernel with `temporary: true`, one home probe at a
time initially, released only after the process has exited (E7).

**Workers**: single-purpose, finite, `temporary: true`, report through the result port. A multi-role
worker launched with a per-role `ramOverride` works (E4) but is not recommended until it is proven that
the role mapping can never mismatch.

**Desktop**: core owns all strategy; services own Remote API deployment, `calculateRam` measurement,
root inventory, pairing, persistence and reconciliation.

**Status panel**: render into the kernel's tail window with `ns.ui.renderTail`/`printRaw` and the global
React (0 GB [S: `index.tsx:15`, RAM tree]) only if failure isolation can be shown; otherwise a separate
1.60 GB script that reads cached state with `port.peek` (never consuming the result queue). Unmeasured.

---

## 7. Progressive expansion model

Home RAM points are illustrative. Remote capacity usually grows faster than home early on (purchased
servers, more rooted hosts), so decisions should be driven by **free capacity per host and pending
demand**, not by home size alone.

| Home RAM | Persistent | Temporary | Candidates for promotion | Control headroom to keep on home | Productive capacity notes | Bottleneck | Relocation |
|---|---|---|---|---|---|---|---|
| 8 GB | Kernel 2.90 | All probes/agents, one at a time | None | 2.60 (next probe) | Home ~1 thread; remote ~56 weaken threads | Probe serialisation; port bursts | None |
| 16 GB | Kernel | All | `getServer*Ram` in kernel (+0.10) | 2.60–3.60 | Home ~5–6 threads | Same | None |
| 32 GB | Kernel (+0.10, +0.15 if batching) | Contract read/attempt (6.6/11.6) when idle | Reaper `kill` into kernel only if terminations are frequent (+0.50) | Largest queued agent | Home ~15 threads | Batch planning CPU (desktop) | Consider F if purchased servers exist |
| 64 GB | Kernel | Contracts, purchases | Stock tick agent once TIX/4S exist (≈15 GB: prices, positions, forecast, buy/sell); gang agent in BN2 | Largest agent + one probe | Home becomes a minor share of capacity | Message volume from many workers | F optional |
| 128 GB | Kernel; tick agents | Singularity actions at SF4.1 (×16 costs, 8–80 GB each) | Bladeburner agent | Largest Singularity agent | — | Singularity RAM under SF4.1 | F frees home for Singularity |
| 256 GB | Kernel; tick agents | Corporation agents (10/20 GB per call) | Player-work agent at SF4.2/4.3 | Corp agent sizes | — | CPU of in-game agents | F |
| 1 TB+ | Kernel; tick agents | Rare probes | Elastic kernel (G) could absorb probes | Negligible | Thousands of workers | Port throughput and per-worker messages: aggregate per batch, not per worker | F |

How the desktop should decide (proposal): promote a function or agent to persistent only when (a) its
measured transient launch frequency × size exceeds its persistent cost over the same window, (b) the
promotion leaves the configured control headroom on the host, and (c) a tick or latency requirement
exists that transient launches miss. Demote by draining and restarting, never by force.

Changing configuration safely: the kernel is replaced by **handoff**, not kill-and-restart: the new
instance starts with a handoff token, authenticates, receives the launch registry and pending operations
from the desktop (which holds the durable copy), then the old instance stops accepting plans, drains its
port into the desktop, and exits. Process ownership survives because it is recorded by job id on the
desktop and reconciled with `ps` after the handoff; authentication state is per instance by design; PIDs
are revalidated, not trusted. [A — not tested]

---

## 8. Per-module computational offloading analysis

Full per-system table (22 systems × 10 questions) in
[COMPUTATIONAL_OFFLOADING_REVIEW.md](COMPUTATIONAL_OFFLOADING_REVIEW.md). Key conclusions:

- External computation reduces in-game RAM only where it replaces charged helpers: coding contracts,
  corporation, IPvGO analysis (8–16 GB per function), Stanek placement checks, gang/Bladeburner
  estimators, `hackAnalyze*`/`growthAnalyze*` (1 GB each). Formulas are already free in-game.
- It reduces main-thread CPU for searches (batching, Stanek, IPvGO, corporation), which matters because
  scripts share the game's JavaScript thread.
- Stock, gang, Bladeburner and hash spending need in-game tick agents that execute desktop policy.
- Desktop–runtime latency (1–9 ms) is never the limiting factor; desktop availability is.

---

## 9. Scheduling and execution recommendations

1. **Reservations live in both places with different meaning.** The desktop keeps planning
   reservations (capacity it intends to use). The kernel keeps only in-flight launch bookkeeping. Neither
   guarantees RAM: the game's check at `exec` is final, and unrelated player scripts can take RAM at any
   time (E6). [L]
2. **Validate at launch, not only on arrival.** The kernel checks plan identity, epoch and expiry on
   arrival, then launches; a PID of 0 is a rejection for that placement.
3. **Send complete plans, not individual commands**, for anything with internal timing (batches) or
   atomic intent (multi-host). Each plan carries plan id, epoch, expiry, placements, landing times
   relative to a reference, and an abort policy. Simple single actions can be single-step plans.
4. **Time-sensitive work**: the desktop expresses landing times; the kernel converts them to
   `additionalMsec` at launch using fresh `get*Time` values (+0.15 GB) or durations supplied in the plan,
   and launches the whole batch in one synchronous loop. Measured intra-batch spread ≤ 1.2 ms [L: E8].
   A persistent local scheduler is not needed for HWGW. It may be needed for very long pipelines in a
   throttled background tab; document that SynthNode's timing guarantees apply to Steam and to visible
   browser tabs [S/D].
5. **Partial multi-host execution**: launch in a defined order (weakens first), stop at the first
   rejection, report exactly which placements started, and let the plan's abort policy decide between
   letting started jobs finish and cancelling owned PIDs through a reaper agent (E6 rollback restored RAM
   exactly). Never describe multi-host launch as atomic.
6. **Unrelated player activity**: treat RAM not attributed to SynthNode as unavailable; refresh host
   inventory after any rejection; never kill unowned processes.
7. **Long-lived workers**: prefer finite workers. Persistent agents get a lease (expiry) renewed by
   the desktop; on lease expiry they finish the current tick and exit.
8. **Outstanding operations across disconnects** are tracked by the kernel's launch registry and
   reported on reconnect; the desktop keeps the durable record and reconciles with a process probe after
   any kernel restart.
9. **Stale plans expire** by absolute deadline (in game time, `Date.now()`), checked on arrival and before
   each launch; batches also carry a "not before / not after" launch window.
10. **Economically significant operations** (purchases, upgrades, augmentations, installs, resets) carry
    idempotency keys and budgets; results are reconciled by reading the resulting state (money, owned
    items) rather than trusting the command result alone. Uncertain outcomes are never retried blindly.
11. **Income accounting**: when the kernel is the launching parent, `ns.self().onlineMoneyMade` grows by
    each child's earnings as it exits [S]; combined with per-worker `hack` return values reported in
    messages this gives attribution at 0 GB. `getMoneySources` (2.60 GB probe) gives the player-level
    ledger. [A for the combination; not measured live]

---

## 10. Capability discovery recommendations

Facts and their sources:

| Fact | Source | Cost |
|---|---|---|
| Game version, commit, platform | `ui.getGameInfo` in kernel | 0 |
| API presence and cost | Versioned descriptor bundled with the desktop; optionally `getFunctionRamCost` | 0 |
| BitNode, active SF levels, owned augmentations, BitNode options, reset times | `getResetInfo` probe at kernel start and on demand | 2.60 GB probe |
| Programs (port openers, Formulas.exe) | `fileExists` probe | 1.70 GB probe |
| Player stats, money, factions, jobs, city, karma | `getPlayer` probe | 2.10 GB probe |
| Gang / Bladeburner / corporation membership | Kernel flags | 0 |
| Market access tiers | `stock.has*` probe | 1.80 GB probe |
| Root status | Remote API `getAllServers` (discovered hosts only) or `hasRootAccess` | 0 / 0.05 |
| Script RAM | Remote API `calculateRam` | 0 |
| Host availability, free RAM | Topology probe; `exec` result | 2.15 GB probe |

Design:

- **Versioned descriptors on the desktop** (data, not code): capability id, supported game versions,
  required facts, a predicate from a small fixed vocabulary (fact equals / at least / owns program /
  member of / any-of / all-of), probe ids, action ids, RAM reference, risk class, freshness. This is a
  lookup table with boolean combinators, not a rules engine.
- **The kernel references none of the gated APIs.** Capability evidence comes from probes; the kernel
  only knows how to launch them.
- **Invalidation is event-driven**: a new kernel instance (always after a reset), a changed
  `lastAugReset`/`lastNodeReset`, a program purchase, joining a faction or gang, a failed action with a
  gate error. Polling remains as a slow fallback (minutes), adaptive to module activity.
- **Unknown is a first-class state** and is never treated as true. A capability whose gate cannot be
  established from these facts (e.g. some corporation sub-unlocks, darknet session state) stays unknown
  until a read-only probe or a non-destructive action result establishes it.
- **After a progression reset** every session-scoped observation is discarded; history and configuration
  are kept.

---

## 11. Communication and data transfer recommendations

| Category | Channel | Policy |
|---|---|---|
| Heartbeat | WebSocket | Fixed interval (5 s), both directions |
| Kernel status (allocation, registry size, queue depth) | WebSocket | On change, rate-limited to 1/s |
| Launch acknowledgements and rejections | WebSocket | Immediate, per plan, batched per synchronous launch loop |
| Worker completions | Port → kernel → WebSocket | Aggregated per batch or per second; never one WebSocket message per worker at scale |
| Probe results | Port → kernel → WebSocket | On completion; desktop caches with observation time and epoch |
| Player and money snapshot | Probe | Adaptive: 2–5 s while a dashboard is visible or a budget decision is pending, otherwise 15–60 s |
| Topology and capacity | Probe | On change triggers (root, purchase, rejection), slow fallback |
| Progression facts | Probe | Kernel start and on demand only |
| Commands and plans | WebSocket | Require acknowledgement; idempotent by id |

- **Deltas**: useful only for topology/process inventories once they are large (the 70-host topology is
  5.6 kB); send full snapshots with a sequence number first, add deltas when measured payloads justify it.
- **Batching** worker results is required at scale: per-worker messages cost a port slot each and can
  burst past capacity in one tick (E2).
- **Loss protection**: workers use bounded `tryWrite` retry with a deadline; the kernel drains before
  every wait and on a periodic timer; critical results (purchases, resets) are confirmed by state reads.
- **Ordering**: every WebSocket message carries runtime instance id, epoch and sequence number; the
  desktop discards messages from old instances or epochs and treats gaps as "reconcile needed".
- **Priority**: the kernel processes inbound commands and its result port before collecting telemetry;
  telemetry is dropped (marked stale) rather than queued under pressure.
- **Port ownership**: one result port per runtime instance, chosen by the desktop and recorded in the
  pairing file; envelopes carry instance id so foreign writes are ignored, not consumed blindly.
- **No new messaging infrastructure** is needed: one WebSocket, one result port, structured clone.

---

## 12. Disconnected operation recommendations

| Option | RAM | Complexity | User expectation | Recovery |
|---|---|---|---|---|
| Immediate cessation of new work | 0 | Lowest | Income drops until reconnect | Trivial |
| **Complete already-authorised plans** | 0 | Low | Running batches finish | Reconcile completions |
| Limited continuation (repeat the last authorised plan until a lease expires) | 0 | Medium | Income continues for a bounded time | Must reconcile repeats |
| Minimal local fallback strategy (e.g. weaken/grow/hack one target) | +0.10–0.30 GB plus code | Medium | "It keeps working" | Divergence from desktop strategy |
| Comprehensive standalone automation | Large | High | Duplicates the desktop | Two strategy engines |

Recommendation: **complete authorised plans; optionally allow lease-bounded repetition of hacking
plans** that the desktop marked repeatable with an explicit lease (for example 30 minutes), and stop at
lease expiry. No local strategy.

Must never continue without a valid authorisation: spending (servers, Hacknet, programs, augmentations,
stock orders beyond an active agent's pre-authorised budget), installs and resets, faction or company
changes, corporation actions, deletions, killing processes other than the kernel's own expired workers,
and any plan past its expiry.

Desktop absence, game restart and prestige:

- Desktop restart mid-session: kernel reconnects by itself (prototype); the Remote API needs the player
  to press Connect unless the reconnection delay is set (offer to explain this in onboarding).
- Game reload / restart: the non-temporary kernel is restored automatically, with a new instance id;
  autoexec is not needed for this (E10). The Remote API auto-connects on load if configured.
- Augmentation install / BitNode change: all scripts stop and all non-home servers are deleted [S]. The
  player must run the kernel again (onboarding task), unless SF4 is available and the user authorised
  SynthNode to install with a callback script. An opt-in autoexec entry helps only on the next load.

---

## 13. Security and reliability findings

1. **Unauthenticated Remote API** (prototype finding, unchanged): whoever listens on the configured port
   gets file read/write on every server and the full save. New: `pushFile` writes to any server, rooted or
   not, so deployment discipline (only rooted hosts, only SynthNode paths, ownership markers) is entirely
   the desktop's responsibility.
2. **Pairing credential in the save**: still open. Recommendation: rotate per deployment and on every
   kernel start (the desktop pushes a fresh key, the kernel reads it once and asks the desktop to delete
   the file after authentication). A restored kernel after reload then needs the Remote API to be
   connected (auto-connect makes this the common case) or falls back to re-pair. Proposal D6.
3. **Mutual authentication** is sound (prototype). Add an authenticated per-message MAC or sequence
   binding only if a threat requires it; loopback plus session auth is the current trust boundary.
4. **Session association**: bind sessions to (pairing id, runtime instance id, epoch from
   `getResetInfo`, deployment id). PIDs, filenames and args are not identity (PID reuse observed, E10).
5. **Duplicate execution**: command ids are cached per instance; durable idempotency for economic actions
   belongs to the desktop (keys stored with outcomes) and is checked against game state after restarts.
6. **Process identity and ownership**: job id in the worker's arguments plus the launch registry; ownership
   markers in deployed files; never kill by filename or directory prefix.
7. **Malformed or foreign port messages** are ignored by envelope check; the result port is not a trust
   boundary (any script can write to any port) — results that trigger economic decisions must be
   confirmed by state.
8. **Dynamic RAM violations** kill the script and open a modal dialog (E3, E4). Any use of overrides must
   be generated by tooling that guarantees allocation ≥ calls, and tested with `calculateRam`.
9. **Remote API overreach**: `getAllServers` reveals undiscovered hosts and darknet presence; `getSaveFile`
   reveals everything. Using either for strategy would read information the player has not unlocked.
   Restrict use (D8).
10. **Responsibility allocations that would add risk** (not recommended): placing strategy in the kernel
    (two authorities), letting the in-game panel send commands, generic "call ns function X" commands,
    replaying uncertain economic actions after reconnect.

---

## 14. Experimental methods and results

Ten experiments in a locally built 3.0.2 browser game, fresh disposable save, driven only through the
Remote API and the Terminal: [RUNTIME_BOUNDARY_EXPERIMENTS.md](RUNTIME_BOUNDARY_EXPERIMENTS.md).

| Experiment | Headline result |
|---|---|
| E1 RAM variants | exec-only kernel 2.90; run+exec 3.90; zero-cost observations add 0; probes 1.70–3.60 |
| E2 exec-only dispatch | 58 workers across 8 hosts from home with `exec` only; admission failure returns 0 in < 1 ms; burst of 58 `write`s lost 8 |
| E3 Runtime ramOverride | Grows on demand; never shrinks below used functions; violation = kill + modal dialog |
| E4 Per-role worker override | 2.00 GB multi-role worker runs at 1.75 for weaken; 1.60 is killed |
| E5 Port semantics | Eviction, tryWrite, nextWrite race, structured clone confirmed |
| E6 Partial launch | Partial launch reported; owned rollback restores RAM exactly; preventDuplicates works |
| E7 Probe cycle | Sub-ms round trips; probe still alive at message time in 30/30 runs; immediate RAM reuse fails |
| E8 HWGW timing | ≤ 1.2 ms spread within a batch, order always correct (foreground) |
| E9 Remote API reach | pushFile to unrooted host OK; getAllServers gives root inventory; 42 files deployed in 24 ms |
| E10 Reload | Kernel restored with new PID; temporary scripts gone; autoexec first; Remote API auto-reconnect |

Not measured: Steam timing, hosted browser, background tabs, worker counts above ~60, CPU load,
SF-dependent behaviour, status panel rendering.

---

## 15. Outstanding uncertainties

1. Hosted browser build: Local Network Access behaviour for both channels (unchanged from prototype).
2. Background-tab throttling impact on batch timing in browsers (documented behaviour, not measured);
   whether SynthNode should warn or degrade batching when the tab is hidden (`document.hidden` costs
   25 GB to read via `document`; a WebSocket-side heuristic is needed instead).
3. Scale: CPU cost and port throughput with thousands of workers; worker-result aggregation design.
4. Elastic kernel (D4) policy acceptability and its failure modes in long sessions.
5. Status panel: real cost and isolation of rendering in the kernel versus a separate script.
6. Whether using `getAllServers` for root inventory of discovered hosts is acceptable to the owner (D8).
7. Formulas-equivalent external models before Formulas.exe (D9).
8. Singularity callback scripts after install: behaviour with the kernel and pairing rotation.
9. Darknet: placement of agents on moving hosts; untested.
10. Steam on Linux/macOS, Firefox, Safari: untested.

---

## 16. Recommended architectural decisions (proposals for owner approval)

| Id | Proposal | Basis |
|---|---|---|
| D1 | Adopt the **exec-only persistent kernel** (2.90 GB) as the runtime baseline instead of the 2.60 GB run-only kernel with transient dispatch. Revise the persistent target from ≤ 2.60 to ≤ 3.00 GB, with additions justified by measurement | §1 items 1–2, §5 |
| D2 | Use the **Remote API as the primary deployment and RAM measurement path**, deploying only to rooted hosts and only SynthNode-owned paths; keep an in-game `scp` agent as fallback | E9 |
| D3 | **Desktop sends complete plans; the kernel validates and launches whole batches; the game's `exec` result is final admission.** No persistent local scheduler for HWGW | §9, E6, E8 |
| D4 | Decide whether **runtime `ns.ramOverride`** (elastic kernel, per-role workers) is an acceptable resource-control mechanism. Recommendation: allow it later, only through generated, tested allocation tables; not in the first runtime | E3, E4 |
| D5 | **Disconnected operation**: complete authorised plans; optional lease-bounded repetition of hacking plans; never spend, reset or change progression without a live authorisation | §12 |
| D6 | **Pairing key lifecycle**: rotate per deployment and per kernel start; delete the file after use; re-pair when the Remote API is unavailable | §13.2 |
| D7 | **Persistent agents only for tick-driven modules** (stock, gang, Bladeburner, hashes) executing desktop policy with budgets and leases | §8, §7 |
| D8 | **Remote API information policy**: `getAllServers` only for hosts already discovered in-game; never `getSaveFile` or save parsing for strategy or telemetry | §13.9 |
| D9 | **Formulas policy**: external hack/grow/time models may use only ungated current-state data until Formulas.exe is owned; projections equivalent to `formulas.*` require Formulas.exe | §8, offloading §1 |
| D10 | **Recovery UX**: the kernel is non-temporary (restored on load); manual `run` after augmentation installs is a supported onboarding step; autoexec is opt-in and never overwrites an existing value | E10, §12 |
| D11 | Treat the **relocated kernel** (on a rooted or purchased host) as an optional mid-game placement, re-bootstrapped on home after every install | §5 F |

Decision 0002 (communication) is unaffected in structure; D2, D6 and D8 refine it. Decision 0003
(desktop-first) is unaffected.

---

## 17. Proposed follow-up validation tasks

1. Repeat E2, E7 and E8 on Steam (Windows) to measure timing and confirm absence of background
   throttling; owner's machine, non-destructive, prototype folder only.
2. Hosted-browser manual test (already outstanding for Decision 0002), adding a hidden-tab batch timing
   check.
3. Scale test with purchased servers in a disposable save: 500–5 000 workers, per-batch aggregation,
   port capacity 50 vs larger, main-thread CPU (Performance API).
4. Kernel handoff prototype (§7): registry transfer, drain, reconcile with `ps`.
5. Status panel prototype: tail render in kernel vs separate 1.60 GB script; measure RAM, CPU, isolation.
6. Pairing rotation and file deletion with reload and Remote API offline (D6).
7. Augmentation install in a disposable save: confirm deletion of non-home runtime files, kernel restart
   path, and `installAugmentations(cbScript)` behaviour when SF4 is available.
8. Income attribution: compare `self().onlineMoneyMade`, worker-reported `hack` returns and
   `getMoneySources` over a fixed interval.
9. Lint rule and CI check: compute `calculateRam` for every runtime file in a headless game build and fail
   on any increase not recorded in a budget file.
