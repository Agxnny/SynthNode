# Architecture overview

Status: foundation baseline; transports and framework choices require validation.

The integrated prototype implements this architecture with the owner's 2026-12-14 requirements. The main difference is that disconnected operation is fail-closed. See [INTEGRATED_PROTOTYPE.md](INTEGRATED_PROTOTYPE.md) and [decision 0004](../decisions/0004-integrated-prototype-runtime-model.md) (proposed).

## Components
- Desktop: authoritative strategy, user configuration, compute, persistent history and command authorization.
- Core: planning, optimization, scheduling plans and game-independent algorithms.
- Runtime: minimal kernel, capability and RAM discovery, local resource validation, specialized agents and workers. Actual game state is authoritative in Bitburner.
- Protocol: versioned schemas for commands, results, telemetry, capability changes, heartbeat and synchronization.
- Mobile: Android monitoring, stale-state indicators and limited authorized game commands.
- Relay: optional self-hostable routing service, never an automation authority.

## Interfaces
Use the official Remote API for deployment, file verification and game-native RAM analysis where supported; investigate a separate authenticated runtime WebSocket for live telemetry and action requests. Bind local game endpoints to loopback by default. Do not assume the deployment API authenticates the game or supports launching scripts.

The desktop sends complete execution plans; the runtime validates current RAM, capabilities and session, then schedules actions locally. Agents may be one-shot, periodic or persistent. The kernel should remain small enough for fresh-game operation. Actual RAM costs must be measured.

## Lifecycle
Distinguish supported, unlocked, affordable, enabled, desirable, active and healthy capabilities. Module states include locked, eligible, starting, active, suspended and failed. Reevaluate dependencies, resource pressure and user permissions. Do not reclaim unrelated player processes.

## Reliability and security
Pair runtime and desktop with revocable credentials; identify installation, runtime instance, protocol version and progression session. Reject stale commands and reconcile after reconnect/reset. Use command IDs and duplicate protection, particularly for spending and resets. Authentication does not attest an unmodified client. Never expose arbitrary Netscript or shell execution remotely.

A disconnected runtime should retain safe basic operation where practical; advanced planning may stop. Define plan expiry and fallback during prototyping. Mobile accesses only the desktop management interface, over LAN/VPN initially, optional encrypted relay later. No mandatory cloud account.

## Technology candidates
C#/.NET, Avalonia, SQLite, ASP.NET Core, TypeScript/JavaScript, Kotlin/Compose and JSON Schema are provisional. Windows first; cross-platform desktop intended. No runtime LLM required.

## Interface scope
The external desktop application is the exclusive full dashboard and primary control surface. A secondary optional in-game status panel may show health and essential cached metrics only; its failure must not affect automation. Android and relay are deferred and not prerequisites for initial desktop release. See [design briefs](../design/README.md) and [decision 0003](../decisions/0003-desktop-first-interface.md).
