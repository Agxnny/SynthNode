# Live integrated test (browser build of Bitburner)

These are **live** tests against the real game. Everything else under `tests/` is simulated.

`SynthNode.LiveHarness` runs the real desktop services (the same `SynthNodeService` that the UI uses) against a local Bitburner build in headless Chromium. Each run starts with a fresh browser profile, so the save is disposable. `game-driver.cjs` drives the game only through player actions: Options → Remote API → Connect, Terminal commands, save, reload, and network emulation (offline). The pairing code is read from the Terminal, as a player would copy it, and is redacted from the transcript.

## Prepare Bitburner 3.0.2 (once)

```sh
git clone --depth 1 --branch v3.0.2 https://github.com/bitburner-official/bitburner-src
cd bitburner-src && npm ci --ignore-scripts && npm run build   # needs Node 24 for the build
```

## Run

```sh
dotnet run --project tests/live/SynthNode.LiveHarness -- --dist /path/to/bitburner-src --out /tmp/live --minutes 16
```

Playwright with Chromium must be installed for Node (`require('playwright')`). The harness binds 127.0.0.1:12525 and 12526, so close SynthNode Desktop first. The output folder receives:

- `results.json`: every check, the samples, RAM measurements and shutdown reports.
- `transcript.txt`: the full log.
- `game-panel.png`: a screenshot of the in-game panel.

Evidence from the runs for this prototype is in `docs/development/TEST_RESULTS.md`.

## Strategy scenario (0.2.0)

```sh
DISPLAY=:99 dotnet run --project tests/live/SynthNode.LiveHarness -- --dist /path/to/bitburner-src --out /tmp/live --only strategy \
  --ui src/desktop/SynthNode.Desktop/bin/Release/net10.0/SynthNode.dll
```

`--only strategy` runs setup, deployment, pairing and Run. It then runs the strategic coordination phase:

- Autonomous, then Directed money, experience and balanced.
- An objective queue with completions, a blocked objective and an unsupported one.
- Module disable and re-enable across mode changes.
- The financial reserve.
- Pause and Stop.
- Desktop exit and restart, with the persistence checks.

`--ui` (optional, needs an X display with `xdotool` and ImageMagick `import`, and no other SynthNode window) then starts the real desktop application on the same data directory and saves screenshots of its pages (`ui-*.png`).

## What the scenario covers

1. Fresh save; a foreign file at a SynthNode path is refused.
2. Deployment with SHA-256 verification; game-measured RAM.
3. Repair of modified and missing files.
4. Pairing, including a mistyped code; mutual authentication; an unauthenticated command is rejected.
5. Capabilities; Run; rooting; distributed workers. A player script occupies RAM on a SynthNode host.
6. N minutes of automation with samples.
7. Pause and Stop; unrelated processes survive.
8. Desktop shutdown (connection loss); desktop restart and reconciliation.
9. Silent loss (CDP offline) on both sides.
10. Key replacement with `--new-key`: the old key is refused; re-pairing works.
11. In-game panel; killing the panel does not affect automation.
12. Game reload: the kernel is restored and reconnects as a new instance.
13. Kernel killed (`atExit` cleanup); unrelated files and processes unchanged.
