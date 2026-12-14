# Communication feasibility prototype — research report

Status: experimental findings, 2026-12-14; Steam results added 2026-12-15. Nothing here accepts a
decision. Decision 0002 remains *proposed*; this report supplies evidence for its review.

Prototype: [`prototypes/communication-feasibility/`](../../prototypes/communication-feasibility/README.md).
Raw evidence: [`evidence/2026-12-14-browser-3.0.2/`](../../prototypes/communication-feasibility/evidence/2026-12-14-browser-3.0.2/)
(browser build) and [`evidence/2026-12-15-steam-3.0.2-windows/`](../../prototypes/communication-feasibility/evidence/2026-12-15-steam-3.0.2-windows/)
(Steam, section 8.1).

## 1. Summary

Both proposed interfaces work against Bitburner 3.0.2 without modifying the game:

- The **official Remote API** deployed, read back (SHA-256 identical), listed, measured,
  updated and removed prototype files, and refused to delete a running script. It cannot start
  scripts, so **the runtime must be started by the player** (`run synthnode-proto/runtime-a.js`).
- A **Netscript-initiated WebSocket** to a loopback desktop endpoint worked from inside the game:
  HMAC-SHA256 challenge-response via Web Crypto, mutual proof, heartbeats, live telemetry,
  allowlisted commands with correlated results, duplicate suppression, reconnection after
  desktop drop, desktop crash/restart and runtime restart, and detection of a progression reset.
- **RAM targets are not fully met.** The cheapest persistent runtime that can launch anything
  costs **2.60 GB** (1.60 base + 1.00 `ns.run`), 0.10 GB over the 2.50 GB target. The combined
  runtime costs **3.85 GB**. Details in section 6.

The full live results come from the browser build of v3.0.2 compiled from the official tag and
run in headless Chromium 158 on Linux. A second live run on the **Steam (Electron) v3.0.2 build on
Windows 11** reproduced every result it covered, with identical RAM figures; both channels arrive
with Origin `file://` there, which the default allowlist accepts (section 8.1). The officially
hosted browser build is still **unverified** (section 8).

## 2. Environment and versions

| Item | Value | How established |
|---|---|---|
| Latest Bitburner release | v3.0.2 (tag dated 2026-11-30, commit 5b36fe2) | `git ls-remote --tags` of bitburner-src; `dev` is 3.1.0 (unreleased, not tested) |
| Game under test | v3.0.2 browser build, built from tag with Node 24.24 + webpack | Banner `Bitburner v3.0.2 (5b36fe2)`; runtime reported `ns.ui.getGameInfo()` = 3.0.2 / 5b36fe2 / `Browser` |
| Browser | HeadlessChrome 158.0.8127.88, Linux x86_64; page served from `http://127.0.0.1:8017` | `navigator.userAgent`; `isSecureContext` = true |
| Desktop prototype | .NET 10.0.116 SDK (Ubuntu 24.04 package), ASP.NET Core Kestrel (shared framework) | `dotnet --version` |
| Starting home RAM | 8.00 GB | Source (`PlayerObjectGeneralMethods.ts` maxRam 8) and live `free` on a new save |
| Base script cost | 1.60 GB | Source (`RamCostConstants.Base`) and live `mem` |

.NET 8 was available but reached end of support in November 2026, so .NET 10 (LTS) was used.

## 3. Test categories and results

| Category | What runs | Result |
|---|---|---|
| Automated unit tests (.NET) | Message validation, authentication, replay, session state machine, command correlation, timeouts, duplicates, Remote API client, deployer ownership rules, pairing storage | 85 passed |
| Simulated integration tests (.NET) | Real Kestrel host over real loopback sockets with simulated runtime and simulated game Remote API | 9 passed (94 total .NET tests) |
| Simulated runtime tests (Node) | Actual `lib.js` with fake `ns` and simulated desktop: auth, impostor desktop, commands, duplicates, RAM exhaustion, reconnect, auth-failure stop, protocol mismatch, killed-script behaviour, C#/JS HMAC interop vector | 12 passed |
| Live game tests | Real Bitburner 3.0.2 browser build driven by `tools/live-browser-harness.cjs` | All scripted steps passed (log in `evidence/`) |
| Live game tests, Steam | Owner's Steam v3.0.2 on Windows 11, README procedure (section 8.1) | All steps run passed; Soft Reset and `rotate-key` not run on a real save |
| Automated tests on Windows | Same suites on Windows 11, host retargeted to .NET 9 (no .NET 10 SDK on that machine) | 94/94 .NET, 12/12 Node |
| Hosted browser build | — | **Not performed** |

Commands: `dotnet test` (in `prototypes/communication-feasibility/dotnet`), `node --test netscript-tests/lib.test.mjs`.

## 4. Official Remote API

### Verified behaviour

Request/response formats were taken from `src/RemoteFileAPI/` at v3.0.2 and matched the
documentation ([remote_api.md](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/Documentation/doc/en/programming/remote_api.md)).
Live results:

| Operation | Live result |
|---|---|
| Connect / detect | Game connected (Options > Remote API); the host's receive loop reports every closure with its close code. After the host was killed the game stayed disconnected until Connect was pressed again |
| `pushFile` ×7 | `"OK"` each |
| `getFile` + SHA-256 | 7/7 identical; content is stored verbatim (no line-ending changes) |
| `getFileNames` | Listed 8 files under `synthnode-proto/` (7 ours + 1 player file) |
| `calculateRam` | Values identical to in-game `mem` (table in section 6) |
| Update | `pushFile` over an existing script: mtime advanced, size changed, re-verified, RAM unchanged |
| `deleteFile` | Removed owned files; running script refused with `Cannot delete a script that is currently running!`; player-created `synthnode-proto/player-notes.txt` kept by the ownership check |
| Unrelated files | Content digest and metadata digest of all non-prototype files unchanged across the run; `player-script.js` present at the end |

Error strings observed live (`probe` command):

| Request | Error |
|---|---|
| Unknown method | `Unknown message received` |
| `getFile` without `filename` | `Invalid params: {"server":"home"}` |
| `pushFile` with `.exe` | `Invalid file extension. Filename: synthnode-proto/x.exe` |
| `getFile` of missing file | `File does not exist. Filename: …` |

### Differences and caveats (from source review unless stated)

- Errors are plain strings, not JSON-RPC 2.0 error objects (documented as `error: string`, so not a discrepancy, but generic JSON-RPC clients will mis-parse them).
- The game is the WebSocket **client**; the tool is the server. There is **no authentication**: whatever listens on the configured port receives full read/write over every text file and script on any server, `getSaveFile` (the entire save) and `getAllServers`.
- Invalid JSON sent to the game throws inside its handler and gets **no response** (source: unguarded `JSON.parse` in `Remote.ts`); clients need timeouts. Not exercised live.
- `pushFile` silently overwrites. Ownership protection must be done by the tool (the prototype checks for an ownership marker before overwriting or deleting).
- Any write updates mtime even if content is identical (`Script.content` setter calls `metadata.edit()` before comparing). Preservation checks should compare content hashes, not mtimes.
- No method starts, stops or lists scripts, or reads game state. `getSaveFile` exposes `Player.identifier` (the "Save ID" shown in Options) but only by transferring the whole save; not used.
- Default *Reconnection delay* is 0 (`Settings.ts`), so after a desktop restart the player has to press Connect again unless they changed it. Observed live: after the host was killed the game did not reconnect by itself.

## 5. Runtime channel

### Transport

`new WebSocket("ws://127.0.0.1:12526/runtime")` from a Netscript module works. Bitburner's RAM
calculator charges only for `window`/`document` (25 GB each) among browser globals; `WebSocket`,
`crypto`, `TextEncoder`, `btoa` are free. Netscript functions may not be called from socket
callbacks while the script awaits `ns.sleep` (concurrency check), so callbacks only enqueue and
the main loop processes events. The loop waits on `ns.asleep(250)`, a wake promise from socket
events, and the result port's `nextWrite()` promise.

Live latency (loopback, browser build): `ping` 4 ms round trip in both configurations;
`telemetry.now` 1 ms (A) / 3 ms (B); immediate worker result 6 ms (A) / 9 ms (B). Agent
collection time in B was 0–10 ms once `nextWrite()` wake-up was added (about 250 ms before,
limited by polling).

### Verification layers

| Layer | Mechanism | Live evidence |
|---|---|---|
| Transport | WebSocket open + loopback bind + browser Origin allowlist | Origin `http://127.0.0.1:8017` logged; disallowed origin refused with 403 (integration test) |
| Authentication | Desktop sends 32-byte random nonce and connection id; runtime replies HMAC-SHA256(key, label, connection id, server nonce, client nonce, instance id, protocol); desktop returns its own HMAC proof which the runtime verifies before accepting commands | `runtime AUTHENTICATED` |
| Protocol compatibility | `protocol`/`minProtocol`/`maxProtocol`; mismatch → error `protocol_unsupported`, close 4002, runtime stops instead of retrying | Unit + Node tests |
| Runtime version | `runtime.version` 0.1.0, configuration A/B | Reported live |
| Game version | `ns.ui.getGameInfo()` (0 GB): version, commit, platform | `3.0.2`, `5b36fe2`, `Browser` |
| Runtime instance | 128-bit random id per script start; PID also reported | Distinguished reconnection (same instance) from restart (new instance) live; PIDs restart at 1 after a reset, so PID is not an identity |
| Game session | `getResetInfo()` → BitNode + `lastAugReset` + `lastNodeReset` | Soft Reset changed `lastAugReset`; desktop logged `GAME RESET / SESSION CHANGE detected` |
| Deployment association | Random deployment id written into `pairing.txt` via Remote API, echoed in the runtime hello | `deployment association MATCH` |

The pairing key is 256 bits from `RandomNumberGenerator`, stored outside the repository with
user-only permissions, and only its fingerprint is logged. Authentication proves possession of
the key, **not** that the game client is genuine or unmodified.

### Security results

| Requirement | Evidence |
|---|---|
| Valid credential accepted | Live, and integration tests |
| Incorrect credential rejected | Live after `rotate-key`: three rejections (`invalid credential`), then the runtime stopped with *re-pair required*; tests |
| Unauthenticated client cannot submit telemetry or run commands | Integration test: telemetry before auth → `unauthenticated` error, close 4003, nothing recorded; commands are never sent to a session before auth; runtime ignores commands until the desktop proof verifies (Node test with impostor desktop) |
| Replay rejected | Captured hello replayed on a new connection → `auth_failed`, close 4001 (integration and unit tests); challenges are single-use, expire after 10 s, client nonces are tracked |
| Unsupported commands rejected | Live: `hack` → `unsupported_command` |
| Invalid arguments rejected | Live: `worker.start {"n":-5}` → `invalid_args` |
| Malformed / oversized input | Error replies; 5 errors or a message over 16 384 chars closes the connection (tests) |

Not covered by this prototype: per-message integrity after authentication (relies on the loopback
TCP connection), encryption (plain `ws://` on loopback), and protection of the key once it is in
the game (see section 9).

### Commands

Allowlist: `ping`, `telemetry.now`, `log.write` (1–200 printable characters, written to the
script log), `worker.start` (launches `worker.js`, which sums 1..n after an optional delay; result
returned through a Netscript port). Every command carries an id and an expiry. The desktop
distinguishes **Ok, Rejected, Failed, TimedOut**; all four were observed live (timed-out worker
results arriving later were recorded as *late* and ignored). Re-sending an id returns the cached
result without re-executing it (live: logged once). When home RAM ran out, `worker.start` returned
`Failed / launch_failed` and the runtime kept working.

### Recovery (live)

| Scenario | Observed |
|---|---|
| Desktop drops connection | Same instance re-authenticated in 0.8–1.0 s |
| Desktop killed (SIGKILL) and restarted | Runtime re-authenticated 4.6 s after the kill (about 1.4 s after the new host was listening); Remote API needed a manual reconnect |
| Runtime killed and restarted | New instance recognised; a killed script opens no further sockets (a bug found live and fixed: before the fix the last loop iteration of a killed script opened one unauthenticated socket) |
| Credential revoked | Bounded: 3 attempts at ~1, 2, 4 s, then stop |
| Soft Reset (disposable save) | All scripts stopped (runtime closed with 1000); prototype files survived on home; after a manual `run`, reset detected |

Backoff is exponential with jitter, capped at 30 s and 60 attempts; authentication or protocol
failures stop the runtime instead of retrying.

## 6. RAM

All values are game-native: `calculateRam` over the Remote API, identical to in-game `mem`, and
consistent with `free` while scripts ran.

| Script | RAM | Breakdown (`mem`) |
|---|---:|---|
| runtime-a.js | **3.85 GB** | base 1.60, getResetInfo 1.00, run 1.00, getServerMoneyAvailable 0.10, getHackingLevel / getServerMaxRam / getServerUsedRam 0.05 each |
| runtime-b.js | **2.60 GB** | base 1.60, run 1.00 |
| agent-telemetry.js | 1.85 GB | base 1.60, getServerMoneyAvailable 0.10, three 0.05 functions |
| agent-reset.js | 2.60 GB | base 1.60, getResetInfo 1.00 |
| worker.js | 1.60 GB | base only |

The Steam build on Windows gave the same `calculateRam` values and the same `mem` breakdowns for
all six scripts, and `free` showed 2.60 / 8.00 GB used with runtime B alone (section 8.1).

Zero-cost APIs used: `ns.ui.getGameInfo`, `ns.read`, `ns.print`, `ns.asleep`, `ns.port.getHandle`
(the older `ns.getPortHandle` and `handle.empty()` print deprecation warnings in 3.0.2),
`ns.writePort`, `ns.atExit`. `ns.writePort` is **also deprecated** in 3.0.2: the Steam run printed
*Accessed deprecated function or property: ns.writePort … Use ns.port.write instead* when the
first worker ran (once per game session). `worker.js` and both agents should move to
`ns.port.write`; its RAM cost was not measured. No RAM-override mechanism or dynamic property access was used.
Bitburner's static analysis charges any identifier whose name matches a Netscript function, even
on unrelated objects, so the code avoids names such as `connect`, `exec` or `kill`.

### Configuration comparison on an 8 GB home

| Measure | A — combined | B — minimal + agents |
|---|---:|---:|
| Persistent | 3.85 GB | 2.60 GB |
| Free while idle | 4.15 GB | 5.40 GB |
| Telemetry overhead | +1.25 GB, permanent | +1.85 GB for a few ms every 5 s; +2.60 GB for reset info |
| Typical peak (telemetry) | 3.85 GB | 4.45 GB (live) |
| Worst simultaneous (runtime + telemetry agent + reset agent) | — | 7.05 GB (calculated) |
| With one worker | 5.45 GB (live) | 4.20 GB (live) |
| Telemetry under RAM pressure | Always works | Fails when no 1.85 GB is free (observed live: `telemetry agent could not start`) |
| Responsiveness | 1 ms telemetry | 0–10 ms telemetry |
| Complexity | Lower | Agents, port correlation, partial data until the reset agent reports |

Against the provisional targets: persistent ≤ 2.50 GB is **not met** by either (B misses by
0.10 GB; the floor for a self-launching script is 2.60 GB because `run` is the cheapest launcher
at 1.00 GB, `exec` 1.30, `spawn` 2.00). Temporary agent ≤ 2.50 GB is met by the telemetry agent
(1.85) but not by the reset agent (2.60). ≥ 3.00 GB remaining on 8 GB is met by both while idle and
by B during routine telemetry (3.55 GB), but not if both agents run at once (0.95 GB).

## 7. Session association between the two channels

Reliable within one desktop run: the desktop writes a random deployment id into `pairing.txt`
through the Remote API, the runtime reads it with `ns.read` (0 GB) and echoes it, so a matching id
proves the runtime runs on the file system the Remote API wrote to. Limits observed:

- A restarted desktop no longer knows the id (logged as *unknown*) unless it persists it.
- The Remote API offers no session identifier other than inside the full save (`getSaveFile`).
- Two games pointed at the same desktop (for example two tabs) were not tested.

## 8. Compatibility

| Environment | Status | Notes |
|---|---|---|
| Browser build v3.0.2, Chromium 158, Linux, page on loopback | **Verified live** | All results above |
| Official hosted build (`https://bitburner-official.github.io`) | **Unverified** | A public HTTPS origin opening `ws://127.0.0.1` falls under Chrome's [Local Network Access](https://developer.chrome.com/blog/local-network-access) restrictions, which Chromium is extending to WebSockets ([blink-dev](https://groups.google.com/a/chromium.org/g/blink-dev/c/O6GMKt44Ups)). Expect a permission prompt or a block; the official Remote API would be affected the same way. Could not be tested here because the local build is itself served from loopback |
| Steam/Electron v3.0.2, Windows 11 | **Verified live** (2026-12-15) | Origin `file://` on both channels, accepted by the default allowlist; `getGameInfo()` platform `Steam`. Details in 8.1 |
| Windows desktop host | **Verified** with a .NET 9 build | Same sources, `TargetFramework` changed to `net9.0` in a temporary copy; .NET 10 on Windows not run |
| Firefox, Safari, macOS, Steam on Linux/macOS | **Untested** | |

### 8.1 Steam results (owner's machine, 2026-12-15)

Environment: Steam Bitburner v3.0.2 (banner `Bitburner v3.0.2 (5b36fe2)`), Windows 11 10.0.26300,
owner's own save (BitNode 1, fresh run, 8 GB home, no other files on home). Host built from this
repository and run on .NET 9.0.20. Evidence:
[`evidence/2026-12-15-steam-3.0.2-windows/`](../../prototypes/communication-feasibility/evidence/2026-12-15-steam-3.0.2-windows/).

| Check | Browser build (2026-12-14) | Steam on Windows |
|---|---|---|
| Remote API connect | Connected | Connected, Origin `file://` |
| `probe` error strings | Four strings in section 4 | Identical |
| Deploy / verify | 7 pushed, 7/7 SHA-256 match | Identical |
| `update` | mtime advanced, RAM unchanged, restored | Identical |
| Runtime Origin | `http://127.0.0.1:8017` | `file://` (no `--allow-origin` needed) |
| Authentication | `runtime AUTHENTICATED`, association MATCH | Identical; game `3.0.2` / `5b36fe2` / platform `Steam` |
| `ping` round trip | 4 ms | 2 ms (A and B) |
| `telemetry.now` | 1 ms (A) / 3 ms (B) | 1 ms (A and B) |
| Immediate worker result | 6 ms (A) / 9 ms (B) | 9 ms (A) / 1 ms (B) |
| Timeout + late result | TimedOut, late result ignored | Identical |
| `hack`, `worker.start {"n":-5}` | Rejected (`unsupported_command`, `invalid_args`) | Identical |
| Duplicate id | Cached result, not re-executed | Identical |
| Desktop drop | Same instance re-authenticated in 0.8–1.0 s | 1.0 s |
| Desktop restart | Re-authenticated; Remote API needed manual Connect | Re-authenticated 13.5 s after the new host started listening (the runtime was in a later backoff step because the host was down for 13 s); Remote API stayed *Offline* until Connect was pressed (reconnection delay 0) |
| Runtime restart (kill A, run B) | New instance recognised | New instance recognised, re-authenticated 2.3 s after the kill |
| Configuration B telemetry | By agent, 4.45 GB peak | By agent, home used 4.45 / 8.00 GB |
| RAM (`calculateRam` and `mem`) | Section 6 table | Identical for all six scripts |
| Removal while running | Running script kept | `runtime-b.js` kept while running, deleted after `kill`; folder empty at the end |
| Deprecation warnings | Not recorded | `ns.writePort` deprecated (section 6) |
| Soft Reset, `rotate-key` | Performed | **Not performed** (owner's real save; rotation would leave a stale key in the save) |

Two differences from the browser build: the Origin value (`file://` on both channels) and the
`ns.writePort` deprecation notice, which was likely present in the browser build too but not captured.

Manual test for Steam on other platforms or by another player: follow the README procedure; record
the game version line, the `origin` printed by the host, `mem` output, and whether
`runtime AUTHENTICATED` appears. If the host logs
`rejected WebSocket upgrade from disallowed origin '<x>'`, rerun with `--allow-origin <x>` and
report `<x>`.

Manual test for the hosted browser build: same procedure in Chrome and Firefox at
`https://bitburner-official.github.io`; note any local-network permission prompt and whether both
the Remote API and the runtime connect.

## 9. Security findings

1. **The Remote API is unauthenticated and powerful.** Any local process that can bind the
   configured port before SynthNode can read and write all scripts and download the save. Keep it
   loopback-only and treat the port as trusted local infrastructure; document this for users.
2. **The pairing key lives in the save.** `pairing.txt` is readable by every in-game script and is
   included in save exports, which players often share. Options: rotate on every deployment
   (cheap with the current design), delete the file after the runtime reads it (but a restart
   then needs a re-deploy), or derive per-deployment keys. Needs a decision.
3. Key delivery travels over the unauthenticated Remote API connection in plain `ws://` on
   loopback; confidentiality equals loopback trust.
4. Authentication is session-level; messages after the handshake are not individually signed.
5. The Origin allowlist only stops other web pages; non-browser clients can send any Origin.
6. No arbitrary execution path exists: four allowlisted commands, validated arguments, ids and
   expiry, no `eval`, no shell, no script name or Netscript function taken from the desktop.

## 10. Failed tests, bugs and deviations

- Found in live runs and fixed: a killed runtime could open one stray unauthenticated socket; the
  desktop never timed out unauthenticated sessions (its tick only reached the authenticated one);
  agent results waited up to 250 ms for polling.
- Found by an automated code review (Codex) and fixed: a non-numeric `seq` or response `id` threw instead of
  being reported as malformed input; the live harness exited 0 after a failed step.
- Found by the automated tests and fixed: the host could drop a connection before flushing its
  close frame; the runtime kept retrying (up to 60 times) a desktop that failed to prove the key.
- Persistent ≤ 2.50 GB target not achievable for a runtime that launches scripts (section 6).
- Deviation: the hosted browser build was not tested. The Steam build was tested on Windows only,
  with the host built for .NET 9 instead of .NET 10, and without Soft Reset or key rotation.
- Found in the Steam run, not fixed: `ns.writePort` is deprecated in 3.0.2 (used by `worker.js`,
  `agent-telemetry.js`, `agent-reset.js`).
- Deviation: duplicate protection is per runtime instance (in-memory cache of 256 results); it does
  not survive a runtime restart.
- Deviation: the report command saves evidence from the current desktop run only; the evidence
  folder keeps the complete transcript across both desktop processes.

## 11. Unresolved questions

1. ~~Steam/Electron Origin value and behaviour.~~ Answered for Windows: `file://` (section 8.1).
   Steam on Linux and macOS not checked.
2. Local Network Access behaviour for the hosted build in current Chrome, and in Firefox.
3. Whether scripts restored on game load (Bitburner saves running scripts unless
   `ExcludeRunningScriptsFromSave`) bring the runtime back after a page reload — not tested.
   *Answered 2026-12-14 ([runtime boundary experiments](RUNTIME_BOUNDARY_EXPERIMENTS.md), E10): yes for
   non-temporary scripts, with new PIDs; temporary scripts are not restored; autoexec runs first. The
   game also reconnects the Remote API by itself about 2 s after load when an address is configured
   (`src/index.tsx:37`), so the manual Connect noted above applies to desktop restarts within a session.*
4. How the player should restart the runtime after augmentation installs and BitNode changes,
   which stop all scripts; the Remote API cannot do it.
5. Behaviour with two game instances connected to one desktop.
6. Pairing key lifecycle (finding 9.2).

## 12. Recommendations (for owner and specification review)

1. Keep the dual-channel design of Decision 0002 as a candidate: both channels work and they are
   complementary (Remote API for files and RAM, runtime channel for state and actions).
2. Revise the persistent-runtime target to **≤ 2.60 GB** (the measured floor), or accept a
   1.60 GB comms-only runtime that cannot launch anything — not useful on its own.
3. Prefer Configuration B's split, but run `getResetInfo()` only once per runtime start (all
   resets stop scripts, so a new instance is the reset signal) and on demand; keep the telemetry
   agent small. Fall back to cached data when no RAM is free, and report it as stale.
4. Treat the manual `run` step as a first-class onboarding and recovery task in the UX.
5. Decide the pairing-key lifecycle before any production protocol work.
6. Complete the hosted-browser manual test before accepting Decision 0002 (the Steam test on
   Windows is done, section 8.1).
7. Replace `ns.writePort` with `ns.port.write` in any production runtime code.

## References

- Remote API documentation and handlers, v3.0.2: `src/Documentation/doc/en/programming/remote_api.md`, `src/RemoteFileAPI/{Remote,MessageHandlers,MessageDefinitions,RemoteFileAPI}.ts` in [bitburner-src](https://github.com/bitburner-official/bitburner-src/tree/v3.0.2)
- RAM costs: `src/Netscript/RamCostGenerator.ts`; static RAM analysis: `src/Script/RamCalculations.ts`
- Concurrency rule: `src/Netscript/NetscriptHelpers.tsx` (`checkEnvFlags`)
- Netscript definitions (`GameInfo`, `ResetInfo`, `ramOverride`): `src/ScriptEditor/NetscriptDefinitions.d.ts`
- Settings defaults (`RemoteFileApiReconnectionDelay`, `ExcludeRunningScriptsFromSave`): `src/Settings/Settings.ts`
- Electron window loading: `electron/gameWindow.js`
- Chrome Local Network Access: https://developer.chrome.com/blog/local-network-access
