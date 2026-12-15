# Integrated prototype: architecture as implemented

Status: prototype 0.1.0 for owner review (not accepted). This document describes what the code on this branch does. Decision [0004](../decisions/0004-integrated-prototype-runtime-model.md) records the runtime model. The wire protocol is in [PROTOCOL.md](PROTOCOL.md).

## 1. Consolidated requirements

These are the owner's requirements from the specification "SynthNode — Integrated Desktop and Runtime Prototype". Where an earlier research proposal disagrees, these requirements win.

| Area | Requirement as implemented |
|---|---|
| Authority | Bitburner is authoritative for game state and admission (exec can refuse). The desktop is authoritative for strategy, configuration and authorisation, and sends execution plans. The kernel validates and executes plans; it never runs code or file names supplied by the desktop. |
| Kernel | Persistent `synthnode/kernel.js`, `ns.exec` (local and remote) and `ns.kill`, **3.40 GB measured in game**. Modern `ns.port` handles only. No dynamic RAM overrides. |
| Capabilities | Temporary probes (`p.*`), one agent (`a.root`) and finite workers (`w.*`). Each references only the APIs it needs. |
| Disconnect | Fail-closed: automation stops, pending plans are invalidated, owned jobs are killed. Nothing is replayed. The desktop reconciles before resuming. |
| External computation | Planning uses only values the probes read through normal, unlocked Netscript functions, plus the game's own `hackAnalyze` and `growthAnalyze`. No save parsing, no internals, no locked APIs. |
| Compatibility | One shared runtime for the browser and Steam builds. Bitburner 3.0.2 is the tested version; other versions are shown as untested. The client is never modified. |
| Scope | Desktop-first. There is a compact optional in-game panel. Android and relay are out of scope. MIT licence; no accounts, hosted services or AI dependencies. |

## 2. Technology selections

| Choice | Version | Notes |
|---|---|---|
| .NET / C# | .NET 10 (SDK 10.0.116 used here) | Self-contained Windows publish; no runtime install needed. |
| Avalonia UI | 11.3.23 | **Deviation:** the specification names Avalonia without a version. 11.3 (stable, mature) was chosen over 12.x to keep the prototype on the line with the widest documentation. Upgrading is a contained change in `SynthNode.Desktop`. |
| MVVM | CommunityToolkit.Mvvm 8.4.2 | Source-generated properties and commands. |
| Loopback endpoints | ASP.NET Core Kestrel (shared framework) | WebSockets for the Remote API and the runtime, bound to 127.0.0.1. |
| Persistence | Microsoft.Data.Sqlite 10.0.16 | One file, `synthnode.db`. |
| Credential storage | Windows DPAPI (ProtectedData 10.0.16), user-only file elsewhere | Behind `ICredentialStore`. Keychain or Secret Service integration for macOS and Linux is a follow-up. |
| Runtime | Plain JavaScript ES modules | No build step, so the deployed file is exactly the reviewed source. TypeScript was not needed. |
| Installer | Inno Setup 6, built in GitHub Actions | Per-user, no administrator rights. |

The Avalonia build-statistics target, which contacts avaloniaui.net while compiling, is disabled in `Directory.Build.targets` so that builds send nothing.

## 3. Repository structure

```
src/
  protocol/SynthNode.Protocol/     wire messages, validation, pairing key, HMAC/HKDF, session channel, authenticator
  core/SynthNode.Core/             game model, resource ledger and allocator, capability registry, hacking planner (no I/O)
  desktop/SynthNode.Application/   application services: loopback host, Remote API client, deployment, pairing,
                                   persistence, credential store, automation controller (SynthNodeService)
  desktop/SynthNode.Desktop/       Avalonia GUI (onboarding wizard and dashboard), the Windows executable SynthNode.exe
  runtime/                         Netscript artifacts and manifest.json (embedded into SynthNode.Application)
tests/
  runtime/                         Node tests of the runtime against a simulated NS API
  dotnet/SynthNode.Tests/          xUnit: protocol, auth, deployment, resources, planner, persistence, simulated endpoint
  vectors/                         shared protocol test vectors (generated from the JavaScript, checked by both sides)
  live/                            live browser-game harness (Playwright + real desktop services)
packaging/windows/                 Inno Setup script, build script, third-party notices
tools/                             RAM estimator, vector generator
.github/workflows/build.yml        CI: tests on Linux; installer on windows-latest as a build artifact
```

## 4. Components and data flow

```
Bitburner (browser or Steam)
  ├─ Remote API client ──ws://127.0.0.1:12525──► Desktop: RemoteApiHub ─► DeploymentService (files, hashes, RAM)
  └─ kernel.js ─────────ws://127.0.0.1:12526/runtime──► Desktop: RuntimeHub ─► SynthNodeService (serial loop)
       ├─ exec ► probes (p-network, p-state, p-reset, p-target) ─┐
       ├─ exec ► agent  (a-root)                                 ├─ result port 7601 ─► kernel ─► "job" message
       └─ exec ► workers (w-hack, w-grow, w-weaken) ─────────────┘
       status port 7602 ◄── kernel (cached status) ──► panel.js (read-only tail window)
```

`SynthNodeService` processes every event, command and timer on one serial work loop, so there are no locks across the state. After each step it publishes an immutable `AppSnapshot`, and the UI renders snapshots only.

## 5. Runtime deployment

- **Manifest.** `src/runtime/manifest.json` lists every file with its role, scope (`home` or `all`), allowlisted script id and expected RAM. The files are embedded in the desktop assembly; nothing is downloaded.
- **Inspection.** Each manifest path is read through the Remote API, normalised (CRLF to LF) and hashed with SHA-256. Each file is classified as **current**, **outdated** (a hash SynthNode deployed earlier), **modified** (owned but changed), **missing** or **foreign** (present but never deployed by SynthNode). Ownership comes from the desktop database and from the game-side record `synthnode/install.txt`, never from the path alone.
- **Deployment.** Nothing is written while any file is foreign or modified, unless the user confirms replacement for that category. After writing, every file is read back and verified by SHA-256. Next come `synthnode/config.txt` (endpoint and ports, no secrets) and the ownership record. Finally, `calculateRam` measures every executable. Partial failures are listed, and deploying again repairs them.
- **Removal.** Only current or outdated owned files are deleted (modified ones only on request). The pairing data is kept unless the user asks to remove it. Player files, including files inside `synthnode/` that SynthNode did not create, are always kept.
- **Remote hosts.** Worker, probe and agent files (scope `all`) are copied only to hosts that the network probe reports as **rooted**, and only after SynthNode or the player rooted them legitimately. The Remote API's ability to write to unrooted servers is never used.
- **Start.** The Remote API cannot start scripts. The user runs `run synthnode/kernel.js` once. SynthNode never changes the game's autoexec setting.

## 6. Identity and authentication

| Identity | Where | Purpose |
|---|---|---|
| Desktop system ID | SQLite settings | Display name, editable (for example `MAIN-PC`). Not a credential. |
| Desktop installation ID | SQLite settings | 128-bit random. Bound into authentication. |
| Game system ID | `synthnode/identity.txt` | Display name, editable from the desktop (`identity.set`) or with `--system-id`. |
| Game installation ID | `synthnode/identity.txt` | 128-bit random, created on the kernel's first start. Bound into authentication. |
| Runtime instance ID | kernel memory | New on every kernel start. Distinguishes restarts and reloads. |
| Connection ID and nonces | per connection | Fresh challenge every time. |

**Pairing.** On first start the kernel generates a 256-bit key with Web Crypto and stores it in `synthnode/credential.txt`. It prints the key as a 52-character base32 code in the game Terminal. The user pastes the code into the desktop once. The desktop accepts the code only if its key id matches the runtime that is waiting, then stores the key with DPAPI. The key itself is never sent over the connection.

**Authentication** (per connection): the desktop sends a challenge, and the runtime replies with a `hello` containing `HMAC(key, runtime transcript)`. The desktop then sends `auth_ok` with `HMAC(key, desktop transcript)`, which the runtime verifies. The transcript binds the connection ID, both nonces, both installation IDs, the instance ID, the key ID and the protocol version. Both sides derive a session key with HKDF-SHA256. Every later message is a frame `{v, s, m, b}`: `s` is a strictly increasing sequence number per direction, and `m` is an HMAC over the direction, the sequence number and the body. Replayed, reordered or tampered frames end the session. Nothing but a `hello` is accepted before authentication; anything else gets `unauthenticated` and close code 4003.

**Revocation and replacement.**
- *Revoke* (Connections → Revoke pairing): if the runtime is connected, the desktop first asks it to rotate its key (`pairing.rotate`), so the old key stops working on both sides. If only the Remote API is connected, it deletes the game's `synthnode/credential.txt` instead. The pairing is then marked revoked, the stored key is deleted, and that key id is refused from then on.
- *Replace*: in the game, run `run synthnode/kernel.js --new-key`. It rotates the key, prints the new code and exits. After that, start the runtime as usual; the desktop shows "presents a NEW key" until the new code is entered.

**Duplicates and clones.** Only one authenticated runtime is accepted at a time. A second runtime with the same game installation ID (two tabs, or a copied save) is refused with close code 4009 and shown in Activity. Two different games with the same display name are still distinguished by their installation IDs.

## 7. Resource management

- **Inventory.** The network probe reports, for every reachable host: rooted, max/used RAM, required ports and level, money, security, operation times and processes (from `ps`, on rooted hosts).
- **Ledger** (`ResourceLedger`):
  - Free RAM = max − used at snapshot − RAM launched after the snapshot − pending reservations − headroom.
  - RAM owned by SynthNode is computed from the snapshot's own process list (SynthNode file plus job tag `sn-<instance>-<n>`). A job therefore counts once: inside the snapshot or after it, never both.
  - Player RAM is reported as "other scripts" and is never reclaimed.
- **Headroom.** By default 4 GB of home is kept free of workers (configurable in Settings). Probes may use it.
- **Control reserve.** On one remote host, room for the two largest probes is kept free of workers, so analysis keeps running when the network is full.
- **Placement.** Deterministic first-fit: largest free host first, ties broken by name. Hosts that are not rooted, have no RAM, lack deployed files, are excluded, or recently refused a launch are not eligible. A refused launch marks its host stale until the next snapshot.
- **Results.** A worker result does not mean its RAM is free. The RAM is released from the ledger when the result arrives, and the next snapshot (which shows whether the process is still alive) is authoritative.

## 8. Basic hacking

The desktop decides everything; workers do one operation and exit.

1. **Root.** Root every reachable server that needs no more ports than the player has openers for. This uses the `a-root` agent, which runs the openers and then NUKE.
2. **Deploy.** Copy worker files to newly rooted hosts, then verify them.
3. **Choose targets.** Rooted, has money, within the hacking level. Prefer targets at most half the player's level. The score is max money divided by minimum security. The choice is sticky: the target changes only for a candidate at least 1.5× better.
4. **Plan.** Weaken until security is within 1 of the minimum. Then grow (with compensating weaken) until money is at least 90 %. Then hack about 50 % (using the game's `hackAnalyze`), with compensating weaken. Threads already in flight are subtracted.
5. **Reassess** every 2 s; refresh the network every 10 s and the player every 15 s. Expansion happens automatically when new hosts become rooted.
6. **Report.** Money hacked and income (60 s window of observed hack results) appear on the dashboard and in Activity.

From 0.2.0 the strategic layer decides the hacking emphasis (money, balanced or experience) and passes a directive to the planner. Money operations follow steps 3–4 within their share of capacity; experience operations use a separate target. See [STRATEGY.md](STRATEGY.md).

**Pause** accepts no new worker plans (the kernel refuses non-probe plans while paused); running workers finish. **Stop** kills every SynthNode job in the game. Neither touches player scripts.

## 9. Disconnected operation and recovery

| Event | Behaviour |
|---|---|
| Socket closes | The kernel detects it at once (close event): automation stopped, jobs killed, pending replies dropped. |
| Silent loss (sleep, network) | Each side sends or expects traffic every second. After 5 s of silence the kernel fails closed and the desktop marks the runtime lost. Measured live: 5.0 s of silence before the kernel shut down; 0 ms shutdown. |
| Browser tab suspended or throttled | Timers in a background tab can be delayed past 5 s, which triggers the same fail-closed path. This is safe: automation stops and resumes after reconciliation. |
| Reconnect | Re-authenticate → `query` → probes (state, reset, network) → kill SynthNode processes left from an earlier instance → panel → resume if the user's intent is Run and "resume after reconnect" is on. |
| Desktop restart | The stored pairing authenticates automatically, followed by the same reconciliation. |
| Kernel killed | `atExit` kills owned jobs, closes the socket and marks the status port as ended. |
| Game reload | The game restores the kernel. A new instance ID reconnects, and the desktop reconciles. |
| Progression reset (augmentation or BitNode) | The reset probe's `lastAugReset` and `lastNodeReset` change. The desktop logs it and replans from fresh probes. After a reset, the player starts the runtime again (autoexec is not changed). |
| Uncertain operations | Results that did not arrive before a disconnect are reported as lost, never re-sent. Hack, grow and weaken change the game only on completion, so killing a worker has no effect. |

## 10. Security limitations

- **Game-side credentials are not protected.** `synthnode/credential.txt` holds the pairing key in plain form. Any script in the game can read it, and it is included in exported saves and cloud saves. Anyone with the key can impersonate this runtime to this desktop, but only to run SynthNode's allowlisted scripts in that game. Do not share saves with untrusted people; rotate with `--new-key` if one leaked.
- **The Remote API is unauthenticated** by Bitburner's design. Any local process that connects to port 12525 first can act as the game toward SynthNode's deployment service. SynthNode binds it to loopback only and treats it as trusted local infrastructure.
- **Loopback traffic is not encrypted.** Frames are authenticated, not encrypted. A local process that can read loopback traffic can observe game data, but cannot forge commands without the key.
- **Authentication proves possession of the key, not an unmodified game client.**
- **The browser Origin allowlist** (`file://`, `null`, the official web build, localhost) only blocks unrelated web pages; it is not authentication.
- **No arbitrary execution.** Plans name script ids from a fixed allowlist; the kernel builds the file names and arguments itself. There is no shell, eval or file-write path from the desktop to the game beyond deployment of the bundled artifacts.
- **Secrets never appear** in logs, activity, the database or diagnostics. The pairing code appears only in the game Terminal (on request) and in the user's paste box.
