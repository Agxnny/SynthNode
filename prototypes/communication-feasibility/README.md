# Communication feasibility prototype

Status: **disposable feasibility prototype**. Not production code, not a protocol commitment, and
not an accepted architecture. Findings are in
[docs/research/COMMUNICATION_FEASIBILITY_PROTOTYPE.md](../../docs/research/COMMUNICATION_FEASIBILITY_PROTOTYPE.md).

The prototype evaluates two independent interfaces between an external application and Bitburner:

1. **Official Remote API** (game connects out to us): deploy, read back, verify, list, measure RAM,
   update and remove prototype-owned files.
2. **Runtime channel** (a Netscript script connects out to us over a WebSocket): HMAC
   challenge-response authentication, heartbeats, telemetry, allowlisted commands and results,
   reconnection.

```
             Remote API (JSON-RPC over WS, game is the client)
 Bitburner  ───────────────────────────────────────────────►  .NET console host
  (home)                                                       127.0.0.1:12525
   runtime-a.js / runtime-b.js
     │  runtime channel (WS, authenticated)                     127.0.0.1:12526/runtime
     └────────────────────────────────────────────────────────►
```

## Layout

| Path | Contents |
|---|---|
| `dotnet/src/SynthNode.Proto.Core` | Protocol validation, HMAC challenge-response, runtime session state machine, command tracker, Remote API client and deployer. No ASP.NET dependency. |
| `dotnet/src/SynthNode.Proto.Host` | Console application: loopback-only Kestrel WebSocket endpoints, console commands, evidence report. |
| `dotnet/tests/SynthNode.Proto.Tests` | xUnit unit tests and simulated integration tests (real host, real loopback sockets, simulated game/runtime). |
| `netscript/synthnode-proto/` | Files deployed into the game under `home:/synthnode-proto/`. |
| `netscript-tests/` | Node.js tests of the Netscript runtime logic with a fake `ns` and simulated desktop. |
| `tools/live-browser-harness.cjs` | Drives a real browser build of Bitburner (Playwright) together with the host. |
| `evidence/` | Logs and reports from live runs. Contain no pairing keys. |

### Netscript files

| File | Role | Game-native RAM (v3.0.2, browser and Steam) |
|---|---|---:|
| `runtime-a.js` | Configuration A: combined persistent runtime (comms + telemetry + worker launch) | 3.85 GB |
| `runtime-b.js` | Configuration B: minimal persistent runtime that launches agents | 2.60 GB |
| `agent-telemetry.js` | Temporary agent: money, hacking level, home RAM | 1.85 GB |
| `agent-reset.js` | Temporary agent: `getResetInfo()` (BitNode, reset timestamps) | 2.60 GB |
| `worker.js` | Harmless worker: sums 1..n, optional delay | 1.60 GB |
| `lib.js` | Shared runtime core (imported, never run directly) | (2.60 GB if run) |
| `pairing.txt` | Generated at deploy time: runtime URL, pairing key, result port, deployment id | — |

## Requirements

- .NET 10 SDK (tested with 10.0.116 on Ubuntu 24.04). On Windows 11 the sources were also built and
  tested with the .NET 9 SDK after changing `<TargetFramework>` to `net9.0`; .NET 10 on Windows and
  macOS were not tested.
- Bitburner 3.0.2. Verified live with a local browser build (Linux) and with Steam (Windows 11).
  Earlier versions were not checked. On Steam both channels connect with Origin `file://`, which
  the host accepts by default.
- For the Netscript tests: Node.js 22 or later. For the live harness: Playwright with Chromium.

No NuGet packages are used by the application; the test project uses xUnit and Microsoft.NET.Test.Sdk.

## Build and test

```bash
cd prototypes/communication-feasibility/dotnet
dotnet build
dotnet test                                   # unit + simulated integration tests
cd ..
node --test netscript-tests/lib.test.mjs      # Netscript runtime logic (simulated)
```

## Running against Bitburner (manual procedure)

Use a save you do not mind experimenting with, or export a backup first (Options > Export Game).
The prototype only writes under `home:/synthnode-proto/`, refuses to overwrite files there that it
did not create, and never deletes anything outside that folder. It does not spend money or change
progression.

1. Start the host:
   ```bash
   cd prototypes/communication-feasibility/dotnet
   dotnet run --project src/SynthNode.Proto.Host
   ```
   On first start it creates a random 256-bit pairing key in your user profile
   (`~/.local/share/SynthNode/prototype/pairing.key` on Linux, `%LOCALAPPDATA%\SynthNode\prototype\pairing.key`
   on Windows). Only its fingerprint is ever printed. `--rotate-key` replaces it.
2. In Bitburner: **Options > Remote API**. Hostname `127.0.0.1`, port `12525`, press **Connect**.
   The host prints `game connected to Remote API endpoint`. Optionally set *Reconnection delay* to a
   few seconds so the game reconnects by itself if the host restarts (the default, 0, does not).
3. In the host console, type:
   ```
   probe        # records Remote API error behaviour
   deploy       # pushes scripts + pairing.txt, verifies every file by SHA-256
   list
   ram          # game-native RAM of each script
   update       # pushes a modified worker.js, verifies, restores
   ```
4. **Start the runtime manually** (the Remote API cannot start scripts). In the game terminal:
   ```
   run synthnode-proto/runtime-a.js      # or runtime-b.js
   ```
   The host prints `runtime AUTHENTICATED`, the game version/platform and `deployment association MATCH`.
5. Exercise commands in the host console:
   ```
   status
   ping
   telemetry
   log hello from SynthNode
   worker 100000
   worker 10 6000 2          # times out on the desktop, result arrives late
   cmd hack                  # not allowlisted -> REJECTED
   cmd log.write {"text":"x"}
   dup                       # same id again -> cached result, not executed twice
   drop                      # desktop drops the connection; runtime reconnects
   report my-run.json        # evidence file (keep it out of the repository)
   ```
   In game, `tail synthnode-proto/runtime-a.js` shows the runtime log and the logged messages;
   `mem synthnode-proto/runtime-a.js` shows the RAM breakdown; `free` shows home RAM.
6. Clean up: `kill synthnode-proto/runtime-a.js` in game, then `remove` in the host. Files you
   created yourself inside `synthnode-proto/` are kept.

### Recovery and failure scenarios

| Scenario | How to trigger | Expected |
|---|---|---|
| Desktop restart | Stop the host (`quit` or kill it) and start it again | Runtime retries with backoff (1, 2, 4 … 30 s, jittered) and re-authenticates. Re-connect the Remote API in game unless a reconnection delay is set. |
| Runtime restart | `kill` then `run` in game | Host reports *new runtime instance: runtime restart*. |
| Connection interruption | `drop` in the host | Host reports *same runtime instance: reconnection* within about a second. |
| Invalid credential | `rotate-key` in the host (without re-deploying) | Runtime is rejected three times, then stops with *re-pair required*. Re-pair with `deploy` and restart the runtime. |
| Removal while running | `remove` while the runtime runs | The running script is kept (`Cannot delete a script that is currently running!`); other prototype files are removed. |
| Progression reset (**only on a disposable save**) | Options > Soft Reset, then `run` the runtime again | All scripts stop. After restart the host logs `GAME RESET / SESSION CHANGE detected`. |

## Automated live harness (browser build only)

`tools/live-browser-harness.cjs` repeats the procedure above against a browser build of the game
in headless Chromium, with a fresh profile each run. It was used with the official v3.0.2 source
built locally:

```bash
git clone --depth 1 --branch v3.0.2 https://github.com/bitburner-official/bitburner-src.git
cd bitburner-src && npm ci && npx webpack --mode production
mkdir .app && cp index.html export.html favicon.ico .app && cp -r dist .app
(cd .app && python3 -m http.server 8017 --bind 127.0.0.1) &
cd <SynthNode>/prototypes/communication-feasibility/dotnet && dotnet build -c Release
node ../tools/live-browser-harness.cjs \
  --game-url http://127.0.0.1:8017/index.html \
  --host-dll src/SynthNode.Proto.Host/bin/Release/net10.0/SynthNode.Proto.Host.dll \
  --out /tmp/synthnode-live [--include-soft-reset yes]
```

`--include-soft-reset yes` performs an in-game Soft Reset; never use the harness with a real save.
