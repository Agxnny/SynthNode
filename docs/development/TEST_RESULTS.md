# Test results

This page records what was executed, where, and what the results were. "Automated" tests run without the game. "Simulated" tests drive the real desktop service against a fake runtime. "Live" tests run the real runtime scripts inside the real game.

# 0.2.0: strategic intelligence and coordination (2026-12-15)

## Summary

| Kind | Where | Result |
| --- | --- | --- |
| .NET unit and simulated integration tests (`tests/dotnet`) | Linux, .NET 10 SDK | 172 of 172 passed (103 existing + 69 new) |
| Node runtime tests (`tests/runtime`) | Linux, Node 22 | 36 of 36 passed |
| Live strategy scenario (`tests/live`, `--only strategy --ui`) | Bitburner 3.0.2 browser build, headless Chromium, fresh save | 65 of 65 checks passed (final run; an earlier run also passed 65 of 65) |
| Live 0.1.0 regression scenario (`tests/live`, default) | Same | 49 of 49 checks passed |
| Real desktop application against the live game | Avalonia app under Xvfb, same data directory and pairing | Screenshots of every main page (below) |
| Self-contained Windows publish (`dotnet publish -r win-x64`) | Linux cross-publish | Succeeded |
| Windows installer | GitHub Actions `windows-latest` (`build.yml`) on the pull request | Built by CI; not installed on Windows in this block |

The new automated tests are in `StrategyTests.cs`, with one simulated service test in `IntegrationTests.cs`. They cover:

- the Autonomous rules, including the fresh-save case before anything is rooted.
- stability: the confirmation window, the minimum dwell, and fluctuations.
- the three control modes and their transitions. Disabled modules stay disabled, and the automatic objective is kept or withdrawn correctly.
- objective creation and validation, progress, completion only on fresh telemetry, queue order, blocked and unsupported objectives, suspend, resume, move, cancel and remove, and faction tracking.
- module lifecycle, enablement and priorities, and the worker-file and Remote API wait reasons.
- focus availability by implementation and capability.
- the budget: reserves, authorisation and each rejection reason, commitments with no double counting, revalidation, and release on disconnect.
- resource coordination: priority tiers, weights and the user reserve.
- the hacking planner under money, balanced and experience directives, with no-directive regression.
- progression resets and disconnects.
- explanation templates.
- persistence across restarts, separation by game identity, the v1 to v2 migration, and unreadable rows.
- through the real service and WebSocket host: strategy loading for the authenticated game, command persistence and loss handling.

## Live strategy run

The evidence is in [`tests/live/evidence/2026-12-15-strategy-3.0.2/`](../../tests/live/evidence/2026-12-15-strategy-3.0.2/):

- `results.json`: the checks and strategy observations.
- `transcript.txt`: pairing codes redacted.
- `ui/`: screenshots of the real desktop application.
- `regression/`: the 0.1.0 scenario.

The game-side Terminal screenshot was not kept, because it shows the pairing code.

The run starts from a fresh save. Deployment, pairing, authentication and Run behave as in 0.1.0. Then:

| Step | Observed in the game |
| --- | --- |
| Autonomous (default), level 1, $1,262 | Money generation: "62 server(s) need more port openers than the 0 you own"; next opener BruteSSH.exe $500k. Automatic objective "Accumulate $500k". 50 threads, all on money operations. |
| Directed › Money generation (75 s) | 50 money threads, 0 experience threads. |
| Directed › Hacking experience | Experience operations took over after **132 s**, once the running money operations finished (they are not killed). Then 41 experience threads and 9 money threads. Experience rose from 0.6 to 4.1 per second; level went from 2 to 14. |
| Directed › Balanced | Both kinds of operation running (9 money, 41 experience; the mix had not yet rebalanced 60 s later, again because running workers finish first). |
| Objectives | Queue: level 18 → money $66.01k → BruteSSH.exe → augmentation. Level 18 completed from telemetry in 1 min 19 s; then the money objective became the head and switched the focus to money; it completed 1 min 56 s later. BruteSSH.exe then stayed at the head, blocked with its price. The augmentation was reported as unsupported. An invalid objective (level 0) was refused. |
| Modules | Disabling network discovery was refused. Disabling basic hacking stopped new launches (no launches in 20 s). Switching to Manual and then Autonomous left it disabled. Re-enabling it resumed hacking. |
| Budget | Minimum reserve set to $100k with game-reported money of $66.5k: reserved $100k, discretionary $0, no commitments. Automated spending stayed off (no module spends, by design). |
| Pause / Stop | Pause and Stop were shown as strategy insights; Stop left no SynthNode workers. |
| Desktop exit | No SynthNode workers in `ps` afterwards; the kernel stayed alive; "Automation suspended because SynthNode Desktop closed." was recorded. |
| Desktop restart | Re-authenticated by itself. Directed mode, primary Hacking experience, secondary Money generation, 6 objectives and 28 decisions were restored. |
| Real desktop app | Started on the same data directory; the player reconnected the Remote API; worker files were re-verified, and 50 threads ran on 7 hosts. Screenshots below. |

Runtime RAM was measured by the game on deployment, and all ten scripts matched their budgets: the kernel is 3.40 GB and `p-state` is 2.20 GB, both unchanged.

### Findings fixed during live testing

The first live run passed 60 of 64 checks. The failures and the changes they led to:

- **Experience shift.** The harness waited 90 s for experience operations, but running money operations at level 2 take longer than that. This is a harness timing issue; the wait now runs until the shift happens, and the time is recorded (132 s).
- **Budget view.** The harness read the budget view before the next evaluation. This is also a harness timing issue.
- **Disconnect decision.** No decision was recorded when the desktop itself closed. This is a product fix: the desktop now records "Automation suspended because SynthNode Desktop closed."
- **Fresh save before Run.** The first assessment, before anything was rooted, said "No automation can contribute" and treated a rootable level-1 target as a lock. This is a product fix: servers that root management can root now count as targets, and hacking waits for root management instead of reporting a lock.
- **Mode switch churn.** Switching from Autonomous to Directed with automatic progression cancelled the automatic objective and re-created it. This is a product fix.

The first capture of the real app (a separate run) found two more issues, which were also fixed:

- After a desktop restart without the game's Remote API, hacking said only that execution resources were unavailable. It now names the hosts that are waiting for worker files and the Remote API.
- A reason was punctuated twice, and the objective value box was too narrow.

After the final run, Activity severity was refined: a module returning to Active is now logged as info rather than a warning.

### Desktop application against the live game

| Page | Screenshot |
| --- | --- |
| Overview | [ui-1-overview.png](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-1-overview.png) |
| Strategy (top, queue, insights, availability and history) | [ui-2-strategy.png](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-2-strategy.png), [-1](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-2-strategy-1.png) … [-4](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-2-strategy-4.png) |
| Automation (modules) | [ui-3-automation.png](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-3-automation.png) |
| Activity | [ui-4-activity.png](../../tests/live/evidence/2026-12-15-strategy-3.0.2/ui/ui-4-activity.png) |

The controls themselves were exercised through the service commands that the UI's buttons call. Clicking each control in the UI was not automated.

## Regression: the 0.1.0 live scenario on 0.2.0

The full 0.1.0 scenario passed 49 of 49 checks on 0.2.0, with strategy in its default Autonomous mode. Highlights:

- $125,266 was hacked in 6 minutes on a fresh save.
- On a socket-close loss, the loss was detected after 302 ms of silence and 8 workers were stopped in 1 ms.
- On a silent loss, it was detected after 5,007 ms and 8 workers were stopped in 0 ms.
- Key rotation, the panel, reload and kernel kill all behaved as in 0.1.0.

## Not verified in 0.2.0

- **The Windows installer.** It is built by CI but was not installed or run on Windows in this block.
- **The Steam build.**
- **Clicking through the Strategy controls in the UI.** Only the service commands behind them were exercised.
- **Long sessions.** No run lasted longer than about 15 minutes, and no BitNode or augmentation reset was done in the game. Reset handling is covered by automated tests only.

# 0.1.0: integrated prototype

## Summary

| Kind | Where | Result |
| --- | --- | --- |
| .NET unit and integration tests (`tests/dotnet`) | Linux, .NET 10 SDK | 98 of 98 passed |
| Node runtime tests (`tests/runtime`) | Linux, Node 22 | 36 of 36 passed |
| Live scenario (`tests/live`) | Bitburner 3.0.2 browser build, headless Chromium, fresh save | 49 of 49 checks passed |
| Self-contained Windows publish (`dotnet publish -r win-x64`) | Linux cross-publish | Succeeded |
| Windows installer build (Inno Setup) | GitHub Actions `windows-latest` | Built by CI and attached to pre-release v0.1.0; desktop tests (including DPAPI) passed on Windows |
| Windows install and desktop behaviour | Windows 26H2, by the owner | Passed (manual), see below |
| Steam build of the game | Windows 26H2, by the owner | Passed (manual), see below |

The integration tests in `IntegrationTests.cs` are simulated: they run the real Kestrel host, protocol, authentication and service loop, with a scripted runtime in place of the game.

## Live run (2026-12-14)

The evidence is in [`tests/live/evidence/2026-12-14-browser-3.0.2/`](../../tests/live/evidence/2026-12-14-browser-3.0.2/): `results.json` holds the checks, samples and measurements, `transcript.txt` holds the log (pairing codes redacted), and `game-panel.png` is a screenshot of the in-game panel.

The run used a fresh save with an 8 GB home and a player-owned script (`hog.js`, 3.6 GB) on `foodnstuff`, to check that unrelated processes are respected. It ran automation for 10 minutes and then exercised the failure scenarios.

### Checks covered

- Deployment: a foreign file at a SynthNode path is reported and never overwritten without confirmation. 14 files are deployed and verified by SHA-256. Modified and missing files are detected and repaired after confirmation.
- RAM: the game's own `ns.getScriptRam` and `mem` match the budget for every script. See [RAM.md](RAM.md).
- Pairing and authentication: the pairing code is printed in the Terminal, a mistyped code is refused, nothing executes before authentication, mutual authentication succeeds, identities are exchanged, and an unauthenticated command is rejected with close code 4003.
- Automation: capabilities are discovered, 7 servers are rooted, and workers run on all 7. The player's RAM is counted as unrelated. Pause launches nothing new, and Stop terminates SynthNode workers while the player's process keeps running.
- Disconnects: after a connection loss the runtime stops all managed workers while the kernel stays alive; nothing starts while disconnected; after the desktop restarts, the runtime re-authenticates and automation resumes only after reconciliation.
- Key rotation: `--new-key` rotates the key once, the old pairing is refused, and re-pairing succeeds.
- Panel and reload: the in-game panel runs (1.60 GB) and closing it does not affect automation. After a game reload the restored kernel reconnects as a new instance, and the Remote API reconnects by itself.
- Cleanup: killing the kernel terminates its workers. Unrelated player files are unchanged and the player's process is still running at the end.

### Measurements

| Measurement | Value |
| --- | --- |
| Kernel RAM (`mem`) | 3.40 GB (1.60 base + 1.30 exec + 0.50 kill) |
| Home free after kernel and panel, fresh 8 GB home | 3.00 GB |
| Connection loss on socket close: silence before detection | 845 ms |
| Silent loss (network emulated offline): runtime silence before detection | 5,006 ms (heartbeat timeout 5 s) |
| Time to stop managed workers once detected | 0 ms in both cases (9 and 8 workers killed) |
| Desktop-side detection of a silent loss | Within the heartbeat timeout; the check took 14.3 s including setup |
| First hack income on a fresh save | Within 2 minutes (sample at 120 s); 7 minutes in the re-run below |
| Money hacked in 10 minutes, fresh save | $208,905 (hacking level 1 to 35); $94,906 in the re-run |
| Workers and hosts during the run | 50 workers on 7 hosts, 108 GB total RAM |

Timings come from a single run on a shared cloud machine. They show the order of magnitude, not a benchmark.

### Re-run after the review fixes (2026-12-15)

After fixing two review findings (grow demand from stale analysis, and stale observations on reconnect), the same scenario passed 49 of 49 checks again. Income started later in this run: the first early hack had 3 threads instead of 12, because the game's hack analysis arrived before the first plan, and at hacking level 1 most hacks fail. Time to first income on a fresh save therefore varies between runs; two runs measured 2 and 7 minutes. The evidence folder holds the first run only.

### Earlier runs

Earlier runs on the same build found problems that are now fixed: a kernel restart was refused after a kill, `--new-key` repeated after a reload, probes had no room on a fresh home, and the planner earned nothing in 16 minutes on a fresh save. The last of these led to the early-income share in the planner (25 % of capacity hacks the target while it is being prepared).

## Owner validation on Windows (2026-12-15)

The owner ran [OWNER_VALIDATION.md](OWNER_VALIDATION.md) with the v0.1.0 pre-release installer on Windows 26H2 and the Steam build of Bitburner. These results are manual and reported by the owner; they were not observed by the developer.

| Section | Result |
| --- | --- |
| A. Install | Passed. No administrator prompt; per-user install. |
| B. Onboarding (Remote API, deployment, kernel start, pairing, mistyped code, identities) | Passed. |
| C. Automation (Run, other scripts counted as unrelated, Pause, Stop) | Passed. |
| D. Connection loss, re-authentication, in-game panel, reload | Passed, with one finding: after SynthNode was restarted, the game's Remote API had to be reconnected by pressing *Connect*. The runtime re-authenticated by itself. Cause: Bitburner's *Reconnection delay* defaults to 0 (no automatic reconnect). The setup guide and docs now recommend setting it to 5 seconds. |
| E. Reinstall keeps pairing and closes the running app | Passed. |
| E. Uninstall removes the program and keeps `%LOCALAPPDATA%\SynthNode` | Passed (as designed). The owner noticed the remaining DPAPI credential file; the uninstaller now asks whether to delete the data too. That new prompt has not yet been run on Windows. |
| E. Pairing code not present in plain text in `%LOCALAPPDATA%\SynthNode` | Passed (search for the code with and without separators found nothing). |
| Key rotation with `--new-key` and re-pairing | Passed. |

## How to reproduce

- Automated: see [BUILD_AND_PACKAGING.md](BUILD_AND_PACKAGING.md).
- Live: see [`tests/live/README.md`](../../tests/live/README.md).
- Windows: follow [OWNER_VALIDATION.md](OWNER_VALIDATION.md).

## Not verified

- The uninstaller's new question about deleting user data (added after the Windows validation).
- The desktop UI showing live data from a game. The UI was rendered on Linux under Xvfb with no game connected (see the screenshots in `images/`). The live run drives the same service the UI reads from, but not the UI itself.
- Throttling of the game in a background browser tab.
