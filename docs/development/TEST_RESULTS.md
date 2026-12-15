# Test results: integrated prototype 0.1.0

This page records what was executed, where, and what the results were. "Automated" tests run without the game. "Simulated" tests drive the real desktop service against a fake runtime. "Live" tests run the real runtime scripts inside the real game.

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
