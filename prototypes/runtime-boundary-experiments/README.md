# Runtime boundary experiments

Status: **disposable experiments** for the [runtime boundary review](../../docs/research/RUNTIME_BOUNDARY_REVIEW.md).
Not production code, not a runtime design, not an accepted architecture. Results:
[docs/research/RUNTIME_BOUNDARY_EXPERIMENTS.md](../../docs/research/RUNTIME_BOUNDARY_EXPERIMENTS.md).

## Contents

| Path | Contents |
|---|---|
| `netscript/sn-exp/k-*.js` | Kernel variants measured for RAM (comms only, run, exec, run+exec, exec+kill, exec+zero-cost calls, elastic) and `k-loop.js`, a stand-in persistent kernel for the reload test |
| `netscript/sn-exp/p-*.js` | Read-only probes (progression, player, topology, processes, programs, market access, money sources, server detail) |
| `netscript/sn-exp/a-*.js` | Agents (rooting, `scp` fallback, transient dispatcher) |
| `netscript/sn-exp/w-*.js` | Workers (no-op, reporting, hack, grow, weaken, multi-role) |
| `netscript/sn-exp/x-*.js` | Experiment drivers; each writes `sn-exp/results/<name>.txt` |
| `tools/harness.cjs` | Builds nothing; serves a local Bitburner build on loopback, acts as the Remote API endpoint, drives the Terminal with Playwright and collects results |
| `evidence/` | `results.json` and `transcript.txt` from live runs. No keys, no save data |

## Safety

Use only with a **disposable save**. The harness creates a fresh browser profile and a fresh save on
every run. The scripts root 0-port servers with NUKE.exe (normal gameplay), launch harmless workers,
hack/grow/weaken n00dles with a few threads, change the Autoexec option for one reload and restore it,
and kill only processes they started. They never use the dev menu, read the save file or touch game
internals. Do not point the harness at a real save.

## Running

Requires Node 18+ (Node 24 to build the game), Playwright with Chromium, and `npm install` in this
folder (`ws`).

```bash
git clone --depth 1 --branch v3.0.2 https://github.com/bitburner-official/bitburner-src.git
(cd bitburner-src && npm ci --ignore-scripts && npm run build)
npm install
node tools/harness.cjs --dist ./bitburner-src --out evidence/<date>-browser-3.0.2
```

`--dist` is the bitburner-src checkout root (it serves `index.html` and `dist/`). A full run takes about
seven minutes; `--only-reload yes` runs only the reload test. The exit code is non-zero if any step fails.

Manual use in another environment (for example Steam): connect the Remote API to any client that can
`pushFile` the `netscript/sn-exp/` folder to `home`, root the 0-port servers with `run sn-exp/x-root.js`,
copy `w-*.js` to the rooted hosts, then run the `x-*.js` drivers from the Terminal and read
`sn-exp/results/*.txt`.
