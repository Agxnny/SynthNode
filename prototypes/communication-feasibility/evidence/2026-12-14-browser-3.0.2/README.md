# Live run — Bitburner 3.0.2 browser build, 2026-12-14

Produced by `tools/live-browser-harness.cjs --include-soft-reset yes` against the official v3.0.2
source (commit 5b36fe2) built locally and run in headless Chromium 158 on Linux, with a fresh,
disposable save. Desktop host: .NET 10.0.116.

| File | Contents |
|---|---|
| `transcript.txt` | Interleaved harness, in-game terminal and desktop host output for the whole run (both desktop processes) |
| `harness-results.json` | In-game terminal captures (`mem`, `free`, `ps`, `tail`, `ls`) and browser details |
| `host-report.json` | Evidence recorded by the second desktop process (after the simulated crash/restart) |
| `final.png` | Screenshot at the end of the run |

The pairing key file was deleted at the end of the run and the key never appears in these files.
Steam/Electron and the hosted browser build were not tested.
