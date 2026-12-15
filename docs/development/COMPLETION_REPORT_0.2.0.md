# Completion report: strategic intelligence and coordination (0.2.0)

This report maps the owner's specification "SynthNode — Strategic Intelligence & Coordination" to what was built and verified. The design is in [STRATEGY.md](../architecture/STRATEGY.md) and [decision 0005](../decisions/0005-strategic-coordination.md) (proposed). The evidence is in [TEST_RESULTS.md](TEST_RESULTS.md). The work is on a pull request; it is not merged and nothing has been released.

**Status key**
- **Met (live)**: verified in the real game (Bitburner 3.0.2 browser build, fresh disposable save).
- **Met (automated)**: verified by unit tests or simulated integration tests only.
- **Partly met**: some of it is done; the rest is listed.

## 1. Implemented functionality

- **A deterministic strategy engine.** `StrategyEngine` carries out the logical roles from the specification: Strategic Director, Focus Manager, Objective Manager, Module Coordinator, Budget Manager, Resource Coordinator, Decision History and Automation Configuration. It is rule-based and template-explained, and it has no AI dependency.
- **Control modes.** Autonomous, Directed and Manual. Transitions re-evaluate priorities, invalidate pending rule-driven changes and the planner's target memory (through the planning epoch), and never change module enablement.
- **Focuses.** The 20-category vocabulary with computed availability, and primary plus secondary priorities.
- **Objectives.** Measurable objectives with seven states and an ordered queue. Progress is measured against game telemetry. Objectives can be created by the player or generated automatically, are stored per game installation, and are re-evaluated after resets.
- **Module coordination.** Network discovery (required), root management and basic hacking take part through descriptors and lifecycle evaluation. Each has per-game enablement and priority.
- **Hacking integration.** The planner receives a directive. Money, balanced and experience focuses produce different target choices and operation mixes; experience operations use a separate, experience-efficient target.
- **Budget Manager.** Reserves, objective reserves, module permissions and limits, commitments, authorisation, revalidation and rejection reasons. It does no spending.
- **Resource Coordinator.** Priority tiers with weighted water-fill on top of the existing per-host `ResourceLedger`, plus a user network reserve.
- **Stability.** A 30 s confirmation window and a configurable minimum dwell, with forced reassessment on significant events.
- **Decision history.** Structured decisions with conditions, objectives, modules, limitations and previous and new values, written to the Strategy page and to Activity.
- **Desktop.** An Overview strategy card, a new Strategy page, module controls on the Automation page, and financial controls.
- **Persistence.** Schema v2 migration, keyed by game installation.

## 2. Existing components extended or refactored

| Component | Change |
| --- | --- |
| `HackingPlanner` | Accepts a `HackingDirective`. `Plan` now splits into money planning (the 0.1.0 logic, unchanged) and experience planning. Steps and in-flight jobs carry a purpose. With no directive it behaves as before. |
| `Model` | `PlayerState` gains optional hacking experience and factions. `Programs` gains darkweb prices and `NextOpener`. |
| `SynthNodeService` | Evaluates strategy every second and before each plan. It respects module enablement, tags ledger usage by purpose, records experience samples and module failures, and handles disconnects, resets and desktop shutdown in the engine. |
| `Database` | Schema v2 (`strategy_settings`, `objectives`, `decisions`) in a transactional migration. |
| `p-state.js` | Also returns `exp.hacking` from the `getPlayer()` result it already read. RAM is unchanged at 2.20 GB, measured live. |
| Desktop | `MainViewModel.Strategy.cs`, an expanded Overview card, the new Strategy page and Automation modules panel. The home-headroom setting is now persisted. |
| Live harness | A `--only strategy` scenario and `--ui` capture of the real desktop application against the live game. |

## 3. Module integration mechanism (for future modules)

1. Add a `ModuleDescriptor` to `ModuleCoordinator.Descriptors`. It declares the module's id, name, functionality, required capabilities, dependencies, resource needs, supported focuses, and whether it is required, uses the worker pool or spends money.
2. Add a lifecycle evaluator for the module in `ModuleCoordinator`, based on `ModuleFacts`.
3. If it uses the worker pool, add a `ResourceRequest` in the director's directive step. Read `StrategicDirective.Resources.Grant(id)`.
4. If it spends money, call `BudgetManager.Authorize` before acting, `Revalidate` immediately before execution, and `Settle` or `Release` afterwards.
5. Read `StrategicDirective.IsEnabled(id)` before acting. Never enable itself.
6. Extend `FocusCatalog` and `ObjectiveCatalog` if the module makes a focus or objective type available.

Modules do not implement global strategy; they read the directive.

## 4. Supported focuses

- **Selectable**: automatic progression, balanced progression, money generation, hacking experience, custom objectives, and infrastructure expansion (partial: money emphasis plus root management).
- **Shown as not implemented**, with the game's unlock state: program acquisition, player development, faction reputation, augmentation acquisition, hacknet, stock market, gang, sleeves, Bladeburner, corporation, Stanek, IPvGO, darknet and BitNode completion.

## 5. Supported objective types

| Type | Support |
| --- | --- |
| Reach hacking level | Automated |
| Accumulate money | Automated |
| Execution RAM | Partly automated (rooting) |
| Acquire program | Tracked only (blocked with the darkweb price) |
| Join faction | Tracked only |
| Faction reputation | Unsupported (needs Singularity) |
| Install augmentation | Unsupported (needs Singularity) |
| Return to automatic progression | Control entry in the queue |

## 6. Budget management

- The view separates actual money, reserved money (the minimum reserve plus objective reserves), pending commitments and discretionary funds. An objective commitment draws on its own reserve first, so nothing is counted twice.
- Authorisation rejects for these reasons:
  - stale or missing telemetry
  - spending disabled
  - module not permitted
  - invalid amount
  - per-request limit
  - outstanding limit
  - insufficient discretionary funds
- All commitments are released on disconnect and on progression resets.
- No module spends in 0.2.0. Automated spending is off by default, and the setting is shown in the UI as authorisation-only.

## 7. Desktop interface changes

- **Overview:** the strategy card shows the mode, primary and effective focus, direction and reasons, any pending change, the current objective with a progress bar, the hacking plan, blocking conditions, module states and measurements.
- **Strategy page:**
  - control mode buttons
  - primary and secondary focus selection, with hints explaining why the controls are disabled
  - the current direction
  - objective creation and the queue (move, suspend, resume, cancel, remove)
  - opportunities, limitations and blockers
  - financial policy
  - stability and network reserve
  - the full focus availability table
  - decision history
- **Automation page:** a modules panel with enablement, priority, lifecycle, health, blocking conditions and each module's contribution to the current objective.
- **Screenshots:** taken of the real application connected to the live game. See [TEST_RESULTS.md](TEST_RESULTS.md).

## 8. Test results

| Kind | Result |
| --- | --- |
| .NET unit and simulated integration tests | 172 of 172 passed (103 existing and 69 new) |
| Node runtime tests | 36 of 36 passed |
| Live strategy scenario, Bitburner 3.0.2 browser build | 65 of 65 checks passed (twice), including the real desktop app on the live game |
| Live 0.1.0 regression scenario on 0.2.0 | 49 of 49 checks passed |
| Win-x64 self-contained publish (Linux cross-publish) | Succeeded |
| Windows installer | Built by CI on the pull request (`build.yml`); not installed on Windows in this block |

## 9. Runtime RAM changes

None. All ten scripts measured at their budgets in the live run. The kernel is still 3.40 GB and `p-state` still 2.20 GB.

## 10. Performance considerations

- Strategy is evaluated once per second, and before each plan, on the service's single work loop. The evaluation is in-memory and linear in the number of hosts (about 70), objectives and modules.
- Decisions and changed objectives are written only when something changes. Progress is persisted in 1 % steps.
- A focus change does not stop running workers. In the live run, experience operations took over 132 s after the change, once the in-flight money operations had finished.
- Autonomous default hacked $125,266 in 6 minutes on a fresh save in the regression run, in line with 0.1.0 (two 10-minute runs measured $208,905 and $94,906).

## 11. Known defects and limitations

See [KNOWN_ISSUES.md](KNOWN_ISSUES.md), items 11–18.

## 12. Acceptance criteria

| # | Criterion | Status | Evidence |
| --- | --- | --- | --- |
| 1 | Central strategic coordination architecture | Met (automated, live) | `StrategyEngine`; [STRATEGY.md](../architecture/STRATEGY.md) |
| 2 | Autonomous, Directed or Manual control | Met (live) | Live checks "Directed mode accepted", "Manual mode accepted", "Autonomous mode accepted"; `ControlModeTests` |
| 3 | Select supported focuses | Met (live) | Money, experience and balanced selected live; unimplemented focuses refused (`FocusAvailabilityTests`) |
| 4 | Create measurable objectives | Met (live) | Level, money, program and augmentation objectives created live; an invalid objective was refused |
| 5 | Progress evaluated against legitimate game information | Met (live) | Completion from `p-state` telemetry; never from stale data (automated) |
| 6 | Objective queues created and progressed | Met (live) | Level, then money, completed in order; the queue then stopped at the blocked program objective |
| 7 | Unsupported or blocked objectives identified | Met (live) | "Acquire BruteSSH.exe" blocked with the price; augmentation reported as unsupported |
| 8 | Hacking responds to strategic priorities | Met (live) | Worker purposes follow the focus |
| 9 | Money and experience produce different decisions | Met (live) | Money: all threads on money operations. Experience: most threads on experience operations on a separate target |
| 10 | Common module coordination | Met (automated, live) | `ModuleCoordinator`; module states visible live |
| 11 | Enablement and priorities respected | Met (live) | Disabled hacking launched nothing; mode changes did not re-enable it; network discovery cannot be disabled |
| 12 | Financial reserves and budget authorisation | Met (automated); reserve shown live | `BudgetManagerTests`. No live spending by design |
| 13 | Resource coordination extends the ledger | Met (automated, live) | `ResourceCoordinatorTests`; the money and experience RAM split live |
| 14 | Decisions explainable and recorded | Met (live) | Decision history and Activity entries in the transcript |
| 15 | Configuration survives restarts | Met (live) | Mode, focuses, objectives and history restored after the desktop restarted |
| 16 | Functional strategy controls in the UI | Met (live UI capture) | Screenshots of the real app against the live game. Controls were exercised through the same service commands the UI calls; clicking each control was not automated |
| 17 | Existing communication, deployment and automation operational | Met (live) | Deployment, pairing, authentication, rooting and workers in the strategy run; the full 0.1.0 scenario passed 49/49 on 0.2.0 |
| 18 | Disconnect shutdown and ownership safeguards intact | Met (live) | No SynthNode workers after the desktop exited; player processes untouched |
| 19 | Automated and live results documented | Met | [TEST_RESULTS.md](TEST_RESULTS.md) |
| 20 | Maintainable foundation for later modules | Met (design) | Section 3; decision 0005 (proposed) |

## 13. Files

- **New:**
  - `src/core/SynthNode.Core/Strategy/` (7 files)
  - `SynthNodeService.Strategy.cs`
  - `Database.Strategy.cs`
  - `MainViewModel.Strategy.cs`
  - `tests/dotnet/SynthNode.Tests/StrategyTests.cs`
  - `docs/architecture/STRATEGY.md`
  - `docs/decisions/0005-strategic-coordination.md`
  - this report
  - the live evidence folder
- **Modified:**
  - `HackingStrategy.cs`, `Model.cs`
  - `SynthNodeService.cs`, `AppState.cs`, `Database.cs`
  - `MainViewModel.cs`, `MainWindow.axaml`
  - `p-state.js`, the runtime version files
  - the version and packaging files
  - `IntegrationTests.cs`, `kernel.test.mjs`
  - the live harness
  - README, CHANGELOG, INSTALL, INTEGRATED_PROTOTYPE, KNOWN_ISSUES, RAM, TEST_RESULTS

## 14. Decisions requiring owner review

1. Accept decision 0005 (strategic coordination layer).
2. Running workers are not killed on a focus change. Should an opt-in "apply now" be offered?
3. Default stability values: 5-minute dwell and 30 s confirmation.
4. Publish the 0.2.0 installer as a pre-release after merge.

## 15. Recommendations for the next block (Adaptive Hacking & Network Operations)

- Replace the money planner with timed batches. The `HackingDirective` money and experience RAM split stays as the interface.
- Use observed time-to-goal (income rate, experience rate) in the Autonomous rules, and observe TOR router ownership.
- Add the first spending module (purchased servers) through the Budget Manager. It needs owner rules for spending authorisation.
