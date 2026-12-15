# Strategic intelligence and coordination (0.2.0)

This document describes the strategic layer added in 0.2.0. It decides what SynthNode is trying to achieve and why, and coordinates the modules that act on that decision. The layer is deterministic and rule-based. It uses no AI or language-model service at runtime, and every explanation is generated from structured data with fixed templates.

Status: implemented on the branch for the "Strategic Intelligence & Coordination" development block. The design choices are recorded in [decision 0005](../decisions/0005-strategic-coordination.md), which is **proposed** until the owner accepts it.

## 1. Where it lives

| Component | Location | Responsibility |
|---|---|---|
| `StrategyEngine` | `src/core/SynthNode.Core/Strategy/Director.cs` | Strategic Director, Focus Manager and Objective Manager. Evaluates observations, applies stability rules, produces an assessment and a directive, records decisions. No I/O. |
| `FocusCatalog` | `Strategy/Focus.cs` | The 20-category focus vocabulary and its availability. |
| `ObjectiveCatalog` | `Strategy/Objectives.cs` | Objective types, validation, descriptions and measurement against telemetry. |
| `ModuleCoordinator` | `Strategy/Modules.cs` | Module descriptors and lifecycle evaluation. |
| `BudgetManager` | `Strategy/Budget.cs` | Reserves, permissions, limits, commitments, authorisation and rejection reasons. |
| `ResourceCoordinator` | `Strategy/ResourceCoordinator.cs` | Divides execution RAM between modules by priority and weight, on top of the existing `ResourceLedger`. |
| `HackingPlanner` | `src/core/SynthNode.Core/HackingStrategy.cs` | Executes a `HackingDirective`: money and experience planning. |
| Service integration | `src/desktop/SynthNode.Application/Automation/SynthNodeService.Strategy.cs` | Builds inputs, evaluates every second, persists configuration, objectives and decisions, exposes commands. |
| Persistence | `src/desktop/SynthNode.Application/Persistence/Database.Strategy.cs` | Schema v2: `strategy_settings`, `objectives`, `decisions`, keyed by game installation. |
| Desktop UI | `MainViewModel.Strategy.cs`, `MainWindow.axaml` | Overview strategy card, Strategy page, Automation module controls. |

The boundary from decision 0004 is unchanged. The desktop decides; the in-game runtime only executes validated, allowlisted plans; Bitburner is authoritative for game state. The strategic layer adds no runtime commands and no new Netscript calls. The only runtime change is that `p-state` now also reports the player's hacking experience (`exp.hacking`), which `getPlayer()` already returned, so its RAM is unchanged at 2.20 GB.

## 2. Evaluation cycle

The service evaluates the engine once per second and again before every plan. Each evaluation:

1. Reads the operational state (Disconnected, Reconciling, Stopped, Paused or Running), the latest game state and network snapshot, the telemetry freshness, the capability registry and the worker capacity from the ledger.
2. Evaluates every module's lifecycle (section 6).
3. Measures every objective against telemetry and advances the queue (section 5).
4. Chooses a candidate direction from the control mode and rules (section 4), then applies stability (section 8).
5. Keeps or replaces the automatic objective (Autonomous only, and Directed with automatic progression).
6. Builds the directive: the hacking profile, a resource plan and a budget view.
7. Collects insights (opportunities, limitations, blockers) and records significant decisions.

The directive is the only thing modules receive. The hacking planner gets a `HackingDirective` with an emphasis, a RAM limit for money operations and a RAM limit for experience operations.

## 3. Control modes

| Mode | Who chooses the focus | Objective queue | Automatic objectives |
|---|---|---|---|
| Autonomous (default) | The rules in section 4 | Tracked; completions are recognised | Yes |
| Directed | The player: a focus, or the head of the objective queue | Worked from the top | Only with "Automatic progression" and an empty queue |
| Manual | The player: a fixed emphasis (money, experience, balanced, infrastructure) | Tracked only | No |

A mode change:

- increments the planning epoch. The service resets the planner's target memory, so plans made under the old mode are not continued.
- clears any pending rule-driven change and forces an immediate reassessment.
- cancels the automatic objective unless the new mode keeps rule-based direction.
- never enables a module and never restarts the runtime. Workers already running finish their single operation (killing them would gain nothing; see decision 0004).

## 4. Focus and the Autonomous rules

The vocabulary has 20 focuses: Automatic progression, Balanced progression, Money generation, Hacking experience, Infrastructure expansion, Program acquisition, Player development, Faction reputation, Augmentation acquisition, Hacknet development, Stock market, Gang development, Sleeve development, Bladeburner, Corporation, Stanek, IPvGO, Darknet, BitNode completion and Custom objectives.

Availability is computed, not declared:

- **Available**: implemented and usable now (automatic, balanced, money, experience, custom objectives).
- **Partial**: infrastructure expansion. Root management expands execution RAM, but buying servers and home upgrades are out of scope.
- **NotImplemented**: every other focus. The detail text names the game system and whether the game has unlocked it (from the capability registry), but the focus cannot be selected and is never shown as running.

A secondary priority is allowed for the four emphasis focuses. It blends the money share as `0.75 × primary + 0.25 × secondary`.

### Autonomous rules (first match wins)

| Rule | Condition | Focus | Automatic objective |
|---|---|---|---|
| R1 | No rooted server with money is within the player's hacking level | Hacking experience | Reach the level of the first such server |
| R2 | A server scores at least 2× the best comfortable target, needs a level that is not more than `max(10, level/2)` above the current level, and is otherwise accessible | Hacking experience | Reach 2× its required level (the planner prefers targets at or below half the player's level) |
| R3 | Some servers need more port openers than the player owns, and the player cannot afford the next opener on the darkweb | Money generation | Accumulate that opener's price |
| R4 | Otherwise | Balanced progression | None |

Darkweb prices are the Bitburner 3.0.2 values: BruteSSH $500k, FTPCrack $1.5m, relaySMTP $5m, HTTPWorm $30m, SQLInject $250m, and $200k for the TOR router. SynthNode never buys programs; R3 tells the player what to buy. When hacking cannot contribute at all (disabled, locked or failed), the focus is kept and the direction says why.

### Hacking emphasis

| Focus | Money share of hacking capacity | Emphasis |
|---|---|---|
| Money generation, Infrastructure expansion | 100 % | Money |
| Balanced progression | 50 % | Balanced |
| Hacking experience | 10 % | Experience |

The planner handles the two purposes separately:

- **Money operations** are the 0.1.0 planner: prepare the best targets, then hack, grow and weaken. They are limited to the money share of capacity.
- **Experience operations** use a separate target chosen by estimated experience per second of worker time (Bitburner 3.0.2: `3 + 0.3 × base difficulty` per thread, with `minDifficulty = round(base / 3)`). The target is sticky: it changes only when another server scores 25 % higher. The planner weakens it to minimum security, then runs grow with compensating weaken. Grow and weaken give the same experience as hack without spending the server's money.
- RAM that money operations cannot use flows to experience operations.
- Every worker step and job carries a purpose (`hacking.money` or `hacking.experience` in the ledger), so the UI shows which operations serve which goal.

There is no HWGW batching and no timing alignment.

## 5. Objectives

Objectives are measurable outcomes:

| Type | Measured by | Support |
|---|---|---|
| Reach hacking level | `player.hacking` | Automated (experience focus) |
| Accumulate money | `player.money` | Automated (money focus) |
| Execution RAM | Total RAM of rooted hosts | Partly automated (rooting only) |
| Acquire program | Program ownership | Tracked only: SynthNode does not buy or create programs |
| Join faction | `player.factions` | Tracked only |
| Faction reputation | Not measurable yet | Unsupported |
| Install augmentation | Not measurable yet | Unsupported |
| Return to automatic progression | Reached in the queue | Switches the mode back to Autonomous |

States are Pending, Active, Blocked, Suspended, Completed, Cancelled and Failed.

- Completion requires fresh telemetry. Stale data or a disconnected runtime never completes an objective.
- In Directed mode the queue is worked strictly in order. A later objective that is already met is not completed out of order.
- A blocked objective stays at the head with its reason. It is never silently abandoned, and it completes when the player achieves it in the game.
- Unsupported objectives are accepted, so the player can record them. They are blocked with the reason "Unsupported", and SynthNode does not attempt them.
- Each objective may carry a money reserve. The Budget Manager holds that amount for the objective.
- Objectives belong to a game installation and record the BitNode they were created in. After an augmentation install or a BitNode change, objectives are re-measured from fresh telemetry. Automatic objectives are re-derived, and the player's objectives are kept.

## 6. Modules

The modules in 0.2.0 are Network discovery (required, cannot be disabled), Root management and Basic hacking. The lifecycle states are:

- Unsupported
- Locked
- Disabled
- WaitingForDependencies
- WaitingForResources
- Eligible
- Starting
- Active
- Suspended
- Failed

Health is Unknown, Healthy, Degraded or Failed.

- Disabled modules stay disabled through every mode change, focus change, reset and reconnect. Only the player re-enables them.
- After five consecutive failures, a module is marked Failed. Each fresh network snapshot gives a failed module one more attempt.
- Lifecycle changes are recorded as decisions after 30 s of persistence, so a module that flickers between Starting and Active does not flood the history. Locked and Failed are recorded at once.
- Priority (Low, Normal, High) and enablement are stored per game installation.

## 7. Budget Manager and Resource Coordinator

The Budget Manager authorises spending; it never spends. No module in 0.2.0 spends money. The manager exists so that later modules can request authorisation through one path.

Policy settings:

- a minimum cash reserve.
- a global "allow automated spending" switch, off by default.
- per-module permission, a per-request maximum, and an outstanding-total maximum.

Each authorisation returns a decision. A refusal carries one of these reasons:

- NoTelemetry
- StaleTelemetry
- SpendingDisabled
- ModuleNotPermitted
- InvalidAmount
- ExceedsModuleLimit
- ExceedsModuleOutstanding
- InsufficientFunds
- UnknownCommitment

The rest of the manager's behaviour:

- Approved amounts become commitments. A commitment is revalidated before use, and a commitment that fails revalidation is removed.
- Objective reserves are held as part of the reserve.
- On disconnect or a progression reset, all commitments are released.

The Resource Coordinator divides the RAM that is free for automation among the modules:

- It works after the control reserve, the home headroom and the player's own processes.
- It allocates in priority tiers. Within a tier, it water-fills by weight.
- The network reserve setting keeps a share of rooted RAM free for the player's scripts.
- Hacking's grant is split by the money share into money RAM and experience RAM.

## 8. Stability

- Decisions you make yourself (mode, focus, objective queue, module settings) apply at once.
- A rule-driven focus change applies only when two conditions hold. The new direction must persist for a 30 s confirmation window. The current focus must also have been in place for the minimum dwell time, which defaults to 5 minutes and can be set from 1 to 120 minutes.
- Some events force an immediate reassessment. These are:
  - new programs.
  - a change in whether hacking can contribute.
  - a completed objective, or a change at the head of the queue.
  - a reset or reconnect.
  - any player command.
- Disconnected evaluations do not change the focus.

## 9. Decision history and explanations

The engine records only significant decisions:

- mode and focus changes.
- objective creation, activation, completion, blocking, unblocking, cancellation and failure.
- module state and preference changes.
- budget policy changes.
- automation suspended or resumed.
- progression resets.

Each record has a summary, reasons, the relevant conditions (level, money, programs, BitNode), the affected objectives and modules, any limitations, and the previous and current values.

Summaries use fixed templates, for example:

- "Money generation prioritised (was Balanced progression). Generate money for the next port opener."
- "Objective completed because the required hacking level was reached: Reach hacking level 50."
- "Objective blocked because no SynthNode module can achieve it: Acquire BruteSSH.exe."

Decisions are stored (the last 2,000 per game installation), shown on the Strategy page, and written to Activity under the `strategy` category.

## 10. Persistence and game identity

Schema version 2 adds three tables:

- `strategy_settings`: key and value per game installation.
- `objectives`: JSON per objective, with the game installation, position and state.
- `decisions`: JSON per decision, with the game installation and time.

The migration runs in a transaction and leaves the 0.1.0 tables unchanged.

- Configuration is loaded when a runtime authenticates for a game installation.
- A new game gets defaults (Autonomous). The configurations of other games are never applied to it, and the Activity log says so.
- At startup the desktop shows the last active game's strategy, marked as not connected.
- An unreadable objective row is shown as a Failed "Unreadable objective" and is not overwritten.

## 11. Safety

The strategic layer adds no new authority:

- Plans still go through the kernel's allowlist and validation. There is no new command type.
- The engine and the service call no locked APIs. Focuses for unimplemented systems cannot be selected.
- On disconnect:
  - the kernel stops all SynthNode work, as in 0.1.0.
  - the engine marks every module Suspended, releases commitments, increments the epoch and records the suspension.
  - nothing resumes until the game state is reconciled.
- Disabled modules stay disabled.
- SynthNode never terminates player scripts.
- SynthNode makes no purchases, installs and resets, and no other irreversible progression operations. The Budget Manager could authorise spending, but nothing spends in 0.2.0.
