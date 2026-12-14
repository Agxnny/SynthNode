# Runtime boundary experiments — methods and results

Status: experimental evidence, 2026-12-14. Supports the
[runtime boundary review](RUNTIME_BOUNDARY_REVIEW.md). Nothing here accepts a decision.

Code: [`prototypes/runtime-boundary-experiments/`](../../prototypes/runtime-boundary-experiments/README.md).
Raw evidence: [`evidence/2026-12-14-browser-3.0.2/`](../../prototypes/runtime-boundary-experiments/evidence/2026-12-14-browser-3.0.2/)
(`results.json`, `transcript.txt`).

## 1. Environment

| Item | Value |
|---|---|
| Game | Bitburner v3.0.2 browser build compiled from tag `v3.0.2` (commit 5b36fe2) with Node 24.24.0; banner `Bitburner v3.0.2 (5b36fe2)` |
| Browser | HeadlessChrome 158.0.8127.88, Linux x86_64, page served from `http://127.0.0.1:8017`, foreground tab |
| Save | Fresh, disposable save per run (new browser profile). BitNode 1, no Source-Files, 8 GB home, NUKE.exe only |
| Driver | `tools/harness.cjs`: acts as the official Remote API endpoint and types Terminal commands. No dev menu, no save-file reads, no game internals |
| Latest stable release checked | `git ls-remote --tags`: v3.0.2 is still the newest release tag (v3.0.0, v3.0.1, v3.0.2) |

Not covered: Steam/Electron (RAM is identical per the earlier Steam run; timing was not measured there),
the officially hosted build, background-tab behaviour, and saves with progression beyond a fresh BitNode 1.

## 2. Test categories

| Category | Meaning in this document |
|---|---|
| **Live** | Measured in the running 3.0.2 game during the final harness run (exit code 0). Earlier development runs gave the same results unless stated |
| **Source** | Read from the v3.0.2 source at the cited file and line; not exercised live |
| **Calculated** | Arithmetic on live-measured or source RAM values |

## 3. Results

### E1. Static RAM of kernel, probe, agent and worker variants (live)

All values are game-native `calculateRam` results over the Remote API, cross-checked with in-game `mem`
for four kernels (identical breakdowns).

| Script | Netscript calls that cost RAM | GB |
|---|---|---:|
| `k-comms.js` (WebSocket-capable comms skeleton: `ui.getGameInfo`, `read`, `port.getHandle`, `asleep`, `print`) | none | **1.60** |
| `k-run.js` (local launcher, prototype configuration B) | `run` | **2.60** |
| `k-exec.js` (exec-only launcher, local and remote) | `exec` | **2.90** |
| `k-run-exec.js` | `run`, `exec` | 3.90 |
| `k-exec-kill.js` | `exec`, `kill` | 3.40 |
| `k-exec-zero-cost.js` (exec + `gang.inGang`, `bladeburner.inBladeburner`, `corporation.hasCorporation`, `self`) | `exec` | **2.90** |
| `k-elastic.js` (references `exec`, `kill`, `getResetInfo`; first statement `ns.ramOverride(1.6)`) | override | 1.60 (static) |
| `p-progression.js` | `getResetInfo` | 2.60 |
| `p-player.js` | `getPlayer` | 2.10 |
| `p-topology.js` (BFS: `scan`, `hasRootAccess`, `getServerMaxRam`, `getServerUsedRam`, `getServerNumPortsRequired`, `getServerRequiredHackingLevel`) | 6 functions | 2.15 |
| `p-processes.js` | `ps`, `getRunningScript` | 2.10 |
| `p-programs.js` | `fileExists` | 1.70 |
| `p-market-access.js` | four `stock.has*` | 1.80 |
| `p-money-sources.js` | `getMoneySources` | 2.60 |
| `p-server-detail.js` | `getServer` | 3.60 |
| `a-root.js` (five port openers, `nuke`, `fileExists`) | 7 functions | 2.00 |
| `a-scp.js` | `scp` | 2.20 |
| `a-dispatch.js` | `exec` | 2.90 |
| `w-hack.js` / `w-grow.js` / `w-weaken.js` | one HGW call each | 1.70 / 1.75 / 1.75 |
| `w-hgw.js` (all three, role chosen by argument) | `hack`, `grow`, `weaken` | 2.00 |
| `w-noop.js`, `w-report.js` (port writes only) | none | 1.60 |

Port functions (`ns.port.*`), `ns.self`, `ns.ui.*` (except `createConnectLink`), membership flags and
every `formulas.*` function cost 0 GB (source: `RamCostGenerator.ts`; the zero-cost kernel above confirms
three of them live).

### E2. exec-only dispatch on a fresh save (live)

After rooting the seven 0-port servers with NUKE.exe (`x-root.js`): 108 GB rooted RAM in total, of which
100 GB is remote (n00dles 4, foodnstuff, sigma-cosmetics, joesguns, hong-fang-tea, harakiri-sushi,
nectar-net 16 each). `x-launch.js` launched 1.60 GB reporting workers with `ns.exec` only, remote hosts
first, then home.

| Run | Requested | Launched | Received | Lost | `exec` call ms p50 / p95 / max | Worker start latency ms p50 / p95 | End to end |
|---|---:|---:|---:|---:|---|---|---:|
| n20, `port.write` | 20 | 20 | 20 | 0 | 0 / 6.1 / 6.1 | 7.4 / 18.6 | 19 ms |
| n60, `port.write`, consumer drains at once | 60 | 58 | 50 | **8** | 0 / 3.0 / 3.9 | 8.3 / 14.8 | timeout |
| n60, `port.write`, consumer busy 3 s | 60 | 58 | 50 | **8** | 0 / 0.1 / 0.2 | 1.3 / 1.4 | timeout |
| n60, `tryWrite` + 5 ms retry, consumer busy 3 s | 60 | 58 | 58 | 0 | 0 / 0.1 / 0.1 | 0.7 / 0.9 | 3.0 s |
| n200 admission, `tryWrite` | 200 | 58 | 58 | 0 | 0 / 0 / 0.1 | 1.8 / 2.0 | 8 ms |

- `ns.exec` from home launched on home and on every rooted remote host; no `ns.run` was needed.
- Launch beyond capacity returned PID 0 (admission failure) in well under 1 ms and left the dispatcher
  running (142 refusals in the n200 run).
- Latency is dominated by the first compile of a module; repeated launches start in about 1 ms.
- Workers that start in the same tick can all write before the consumer runs. With the default port
  capacity of 50 a burst of 58 lost 8 messages **even when the consumer began draining immediately**.

### E3. Runtime `ns.ramOverride` (live)

`x-elastic.js` starts at a syntactic 1.60 GB override.

| Step | Returned / observed |
|---|---|
| Allocation at start, dynamic usage at start | 1.60, 1.60 |
| `ns.ramOverride(2.9)` | 2.90 (granted) |
| `ns.exec(...)` | PID 4; dynamic usage 2.90 |
| `ns.ramOverride(1.6)` (below dynamic usage) | 2.90 (refused, unchanged) |
| `ns.ramOverride(1000)` (beyond host) | 2.90 (refused, unchanged) |
| `ns.ramOverride(3.4)`, then `ns.kill(pid)` | 3.40, `true`; dynamic usage 3.40 |
| `ns.ramOverride(2.9)` after `kill` was used | 3.40 (refused: once called, a function stays charged) |

`x-elastic-violate.js` called `exec` at 1.60 GB without growing: the game killed it and opened a modal
*RUNTIME ERROR / RAM USAGE ERROR* dialog ("Dynamic RAM usage calculated to be greater than RAM
allocation … Functions in-use: [exec]"). The override therefore cannot avoid paying for functions that
are used; it only defers paying until first use, and it never refunds.

### E4. Per-role worker allocation (live)

`w-hgw.js` (static 2.00 GB) launched with `RunOptions.ramOverride: 1.75` for the weaken role completed
and reported `self().ramUsage` 1.75. The same file launched at 1.60 GB was killed by the dynamic check
before completing (`isRunning` false, no report). A single multi-role worker file is feasible without
paying for unused roles, at the cost of a modal error if the role/allocation mapping is ever wrong.

### E5. Port semantics (live)

| Check | Result |
|---|---|
| 60 `write` calls on an empty port | 10 evicted (oldest first: value 0); port full |
| `tryWrite` on a full port | `false`, nothing evicted |
| `nextWrite()` while data is already queued | still pending after 200 ms (does not resolve for existing data) |
| `nextWrite()` then a new write | resolved |
| Object payload with `Map`, `Infinity`, `BigInt` | all preserved (ports use `structuredClone`, no JSON needed) |
| Function payload | rejected with an error |
| `read` on empty port | `"NULL PORT DATA"` |

Port capacity is the player setting *Options › System › Netscript port size* (`MaxPortCapacity`,
default 50; source `Settings.ts:41`).

### E6. Admission failure, partial launch and rollback (live)

A filler process occupied sigma-cosmetics after the plan was made (standing in for unrelated player
activity). A three-host plan then launched on foodnstuff and joesguns and was refused (PID 0) on
sigma-cosmetics. Killing only the two owned PIDs restored free RAM to exactly 16/16/16 GB.
`preventDuplicates` returned PID 0 for a second launch with identical script and arguments.

### E7. Transient probe cycle (live)

Each probe launched with `exec` on home and answered through a port (5 repeats).

| Probe | GB | Round trip p50 / max ms | Payload chars |
|---|---:|---|---:|
| `p-player.js` | 2.10 | 0.1 / 3.4 | 198 |
| `p-programs.js` | 1.70 | 0.1 / 4.0 | 63 |
| `p-topology.js` (70-host BFS) | 2.15 | 0.8 / 9.4 | 5 638 |
| `p-progression.js` | 2.60 | 0.1 / 4.4 | 379 |
| `p-market-access.js` | 1.80 | 0.1 / 3.1 | 94 |
| `p-processes.js` | 2.10 | 0.1 / 2.7 | 332 |

The probe was **still running when its message was read in every case** (30/30); its RAM was released
within 1.8 ms. Relaunching the 2.60 GB probe as soon as its message arrived, on a home with room for one
copy, failed twice in a row (PIDs `[290, 0, 0]`). A scheduler must wait for the process to exit, not for
its message, before reusing the reservation.

### E8. HWGW landing precision with `additionalMsec` (live)

`x-batch.js` launched H, W1, G, W2 for three batches at the same instant (four hosts) against n00dles,
with landing gaps of 50 ms and `additionalMsec` computed from `getHackTime`/`getGrowTime`/`getWeakenTime`
(49.3 s / 157.6 s / 197.1 s at hacking level 1).

| Batch | Launch skew | Landing error vs plan (H, W1, G, W2) | Order correct |
|---|---:|---|---|
| 0 | 15.3 ms (first compile) | +20.0, +20.3, +21.4, +20.3 ms | yes |
| 1 | 0.1 ms | +5.3, +5.2, +5.9, +5.1 ms | yes |
| 2 | 0 ms | +4.5, +5.3, +5.5, +5.1 ms | yes |

Errors are a common offset (launch latency), not jitter: within a batch the spread was ≤ 1.2 ms. No
persistent local scheduler was required. This is a foreground tab; see the review for background
throttling.

### E9. Remote API reach (live)

| Check | Result |
|---|---|
| `pushFile` to CSEC (not rooted, not discovered) | `"OK"` — no root or discovery check (source `MessageHandlers.ts:92-101`) |
| `getAllServers` on a fresh save | 71 entries with `hostname`, `hasAdminRights`, `purchasedByPlayer` |
| Root inventory after `x-root.js` via `getAllServers` | exactly the 8 hosts the game rooted |
| Deploy 6 worker files to 7 hosts with `pushFile` | 24 ms, 0 GB in-game (replaces `scp`, 0.60 GB) |
| Remote API after page reload | reconnected without user action (source `index.tsx:37`, auto-connect 2 s after load when address and port are set) |

### E10. Game reload: saved scripts, temporary scripts, PIDs and autoexec (live)

Before saving: `k-loop.js` (stand-in kernel, non-temporary) PID 317; w-noop saved-home 319, temp-home 320,
saved-remote 321 (foodnstuff), temp-remote 322. Autoexec set to `sn-exp/x-autoexec.js boot`, game saved
from Options, page reloaded.

| After reload | Observed |
|---|---|
| Autoexec | Ran first as PID 1, `temporary: true`, args `["boot"]`, 1.2 s after reload began |
| Non-temporary scripts | Restored on home and foodnstuff with **new PIDs** (2, 3, 4) and `parent` reset to 0 |
| Temporary scripts | Not restored |
| Stand-in kernel | Restarted (`kloop-starts.txt` shows a second start); in-memory state lost |
| PID reuse | In a development run the kernel had PID 2 both before and after reload: a PID can repeat across loads |

## 4. Reproducing

```bash
# Build the game (Node >= 24)
git clone --depth 1 --branch v3.0.2 https://github.com/bitburner-official/bitburner-src.git
cd bitburner-src && npm ci --ignore-scripts && npm run build && cd ..
# Run the experiments (Playwright with Chromium must be available)
cd SynthNode/prototypes/runtime-boundary-experiments
npm install
node tools/harness.cjs --dist ../../../bitburner-src --out evidence/<date>-browser-3.0.2
```

The full run takes about seven minutes; most of it is waiting for weaken on n00dles at hacking level 1.
`--only-reload yes` runs only the reload test. Exit code is non-zero if any step fails.
