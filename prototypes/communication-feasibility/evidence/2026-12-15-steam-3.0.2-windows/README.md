# Live run: Bitburner 3.0.2 Steam (Electron) on Windows, 2026-12-15

Manual run of the README procedure against the owner's Steam install of Bitburner v3.0.2
(banner `Bitburner v3.0.2 (5b36fe2)`, runtime reported platform `Steam`) on Windows 11
(10.0.26300). In-game steps (Options > Remote API, terminal commands) were performed through
desktop automation on the owner's machine; nothing in the game client was modified.

Desktop host: built from this repository's sources, but **retargeted to .NET 9 (9.0.20 runtime,
SDK 9.0.318)** in a temporary copy because the .NET 10 SDK was not installed on the test machine.
Only the `<TargetFramework>` value differed. The full .NET test suite also passed on this build
(94/94) and the Node tests passed unchanged (12/12).

The save was the owner's (BitNode 1, a fresh run: home had no other files). A copy of the save
folders was taken before the run. Everything the prototype deployed was removed at the end, and the
Remote API settings were restored to their previous values (`localhost`, port 0).

| File | Contents |
|---|---|
| `commands-run1.txt`, `host-run1.log`, `host-report-run1.json` | Desktop run 1: Remote API probe, deploy, verify, RAM, update, preservation; runtime A authentication, commands, timeout, rejection, duplicate, desktop-initiated drop |
| `commands-run2.txt`, `host-run2.log`, `host-report-run2.json` | Desktop run 2: desktop restart, manual Remote API reconnect, runtime A to B restart, configuration B telemetry and worker, removal while running and after stopping |

Local paths were replaced with `<scratch>`. The pairing key never appears in these files (checked
against the key before it was deleted).

## In-game terminal capture (transcribed from screenshots)

```
[home /]> run synthnode-proto/runtime-a.js
Running script with 1 thread, pid 1 and args: [].
Accessed deprecated function or property: ns.writePort
This is no longer supported usage and will be removed in a later version.
Use ns.port.write instead.
[home /]> kill synthnode-proto/runtime-a.js
Killing synthnode-proto/runtime-a.js with pid 1
[home /]> run synthnode-proto/runtime-b.js
Running script with 1 thread, pid 4 and args: [].
[home /]> mem synthnode-proto/runtime-b.js
This script requires 2.60GB of RAM to run for 1 thread(s)
  1.60GB | baseCost (misc)
  1.00GB | run (fn)
[home /]> mem synthnode-proto/runtime-a.js
This script requires 3.85GB of RAM to run for 1 thread(s)
  1.60GB | baseCost (misc)
  1.00GB | getResetInfo (fn)
  1.00GB | run (fn)
  0.10GB | getServerMoneyAvailable (fn)
  0.05GB | getHackingLevel (fn)
  0.05GB | getServerMaxRam (fn)
  0.05GB | getServerUsedRam (fn)
[home /]> mem synthnode-proto/agent-telemetry.js
This script requires 1.85GB of RAM to run for 1 thread(s)
  1.60GB | baseCost (misc)
  0.10GB | getServerMoneyAvailable (fn)
  0.05GB | getHackingLevel (fn)
  0.05GB | getServerMaxRam (fn)
  0.05GB | getServerUsedRam (fn)
[home /]> mem synthnode-proto/agent-reset.js
This script requires 2.60GB of RAM to run for 1 thread(s)
  1.60GB | baseCost (misc)
  1.00GB | getResetInfo (fn)
[home /]> mem synthnode-proto/worker.js
This script requires 1.60GB of RAM to run for 1 thread(s)
  1.60GB | baseCost (misc)
[home /]> free
Total:     8.00GB
Used:      2.60GB (32.50%)
Available: 5.40GB
[home /]> kill synthnode-proto/runtime-b.js
Killing synthnode-proto/runtime-b.js with pid 4
```

The deprecation warning comes from `ns.writePort` in `worker.js` (first worker launched by runtime A).
It is shown once per game session, which is probably why the browser harness, which captured the
terminal only at specific points, did not record it.
