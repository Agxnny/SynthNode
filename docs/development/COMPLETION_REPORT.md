# Completion report: integrated desktop and runtime prototype 0.1.0

This report maps the owner's specification "SynthNode — Integrated Desktop and Runtime Prototype" to what was built and verified. Evidence is in [TEST_RESULTS.md](TEST_RESULTS.md). The implementation is not merged and no release has been published; both wait for the owner.

**Status key**
- **Met (live)**: verified in the real game (Bitburner 3.0.2 browser build).
- **Met (automated)**: verified by unit or simulated integration tests only.
- **Met (owner, Windows)**: verified manually by the owner on Windows 26H2 with Steam Bitburner 3.0.2 (2026-12-15).

## Acceptance criteria

| # | Criterion | Status | Evidence and notes |
| --- | --- | --- | --- |
| 1 | Install the packaged desktop app without development tooling | Met (owner, Windows) | The pre-release v0.1.0 installer installed per-user without an administrator prompt. See [TEST_RESULTS.md](TEST_RESULTS.md). |
| 2 | App launches into guided setup | Met (owner, Windows) | The 7-screen wizard covers the 16 onboarding steps; the owner completed it on Windows. |
| 3 | Establish the official Remote API connection | Met (live) | "Remote API connection detected — Browser build". |
| 4 | Automatic deployment of SynthNode's game files | Met (live) | 14 files deployed through the Remote API. |
| 5 | Deployed artifacts verified | Met (live) | SHA-256 for all 14 files; modified and missing files detected and repaired after confirmation; foreign files never overwritten. |
| 6 | Runtime started by a supported mechanism | Met (live) | The player types `run synthnode/kernel.js` once (the Remote API cannot start scripts). The game restores it after a reload. Autoexec is never changed. |
| 7 | Desktop and game identities visible | Met (live) | `DESK-…` and `GAME-…` identities exchanged and shown; installation and instance IDs recorded. |
| 8 | Persistent key-based mutual authentication | Met (live) | Mutual HMAC challenge-response; re-authentication after a desktop restart without re-pairing. DPAPI storage passed CI tests on Windows and the owner's check found no plain-text code. |
| 9 | Unauthenticated commands rejected | Met (live) | Error `unauthenticated` and close code 4003. |
| 10 | Live game information in the desktop interface | Met (live and owner, Windows) | The live run checks the service the UI binds to; the owner saw live data in the UI on Windows with Steam Bitburner. |
| 11 | Discover legitimate execution hosts | Met (live) | Network probe; 7 hosts rooted with the player's own programs. |
| 12 | Basic autonomous hacking | Met (live) | $208,905 hacked in 10 minutes on a fresh save; first income within 2 minutes. |
| 13 | Workers across available rooted servers | Met (live) | 50 workers on 7 hosts. |
| 14 | Persistent runtime on a fresh 8 GB home | Met (live) | Kernel 3.40 GB plus panel 1.60 GB leaves 3.00 GB free. |
| 15 | Stop terminates owned automation | Met (live) | Only SynthNode workers are killed. |
| 16 | Disconnect stops managed automation | Met (live) | Fail-closed: 845 ms detection on socket close, 5,006 ms on silent loss, 0 ms to stop workers. |
| 17 | Unrelated player files and processes untouched | Met (live) | The player's script and files survive Stop, disconnect, reload and kernel kill. |
| 18 | Reconnection reconciles state before new automation | Met (live) | Resume only after "Game state reconciled". |
| 19 | Actual RAM costs and performance documented | Met (live) | [RAM.md](RAM.md) and [TEST_RESULTS.md](TEST_RESULTS.md). |
| 20 | Reproducible build and installer process | Met (CI) | [BUILD_AND_PACKAGING.md](BUILD_AND_PACKAGING.md), `build-installer.ps1`, `build.yml`, and `release.yml`, which built and attached the v0.1.0 pre-release installer. |

## Operational versus experimental

- **Operational in the browser build:** deployment and verification, pairing and authentication, discovery and rooting, basic hacking, Pause and Stop, fail-closed disconnects, reconnection, reload recovery and the in-game panel.
- **Also operational on Windows with Steam Bitburner (owner-validated):** installation, setup, automation controls, recovery, reinstall and DPAPI storage.
- **Experimental:** the hacking strategy (no batching or Formulas.exe) and the unsigned installer.

## Deviations from the specification

- Avalonia 11.3 was used rather than 12.x (the specification names no version).
- The wizard groups the 16 onboarding steps into 7 screens.
- The muted text colour is `#8593A6` for contrast on the dark background.
- The environment variables `SYNTHNODE_REMOTE_API_PORT` and `SYNTHNODE_RUNTIME_PORT` override the default ports (used for testing beside a running copy).
- Disconnect behaviour and the runtime model are written up as proposed decision 0004. It is not accepted.

Known limitations and open questions are in [KNOWN_ISSUES.md](KNOWN_ISSUES.md).
