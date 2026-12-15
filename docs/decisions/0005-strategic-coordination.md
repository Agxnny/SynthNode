# Decision 0005 — strategic coordination layer

Status: proposed, 2026-12-15. This record comes from the owner's specification "SynthNode — Strategic Intelligence & Coordination". It describes how 0.2.0 implements that specification. It becomes accepted only when the owner approves it.

## Decision

- **One deterministic engine.** Strategic direction is decided by one rule-based engine (`StrategyEngine`) in `SynthNode.Core`. The engine has no I/O, no clock of its own, no randomness and no AI or language-model dependency. The same observations always give the same decision. The specification's logical roles are responsibilities inside this engine and its helpers, not separate services:
  - Strategic Director
  - Focus Manager
  - Objective Manager
  - Module Coordinator
  - Budget Manager
  - Resource Coordinator
  - Decision History
  - Automation Configuration

  Separate services would add coordination problems without adding behaviour at this stage.
- **The desktop owns strategy.** The engine runs in the desktop process, as decision 0004 requires. Its output is a directive that existing modules read. It adds no runtime command, no Netscript API and no new authority. The kernel's allowlist and plan validation are unchanged.
- **Three control modes.** The modes are Autonomous (the default), Directed and Manual. A mode change:
  - increments a planning epoch.
  - discards pending rule-driven changes.
  - never changes module enablement.
- **Hacking emphasis.** Focus is translated into a money share of hacking capacity: 100 %, 50 % or 10 %. The planner runs money operations and experience operations side by side. Experience operations use a separate target and only grow and weaken, so they do not spend the target's money.
- **Running workers are not killed when the strategy changes.** A change applies to new launches, and workers already running finish their single operation. Killing a worker before its operation completes wastes the time it has run, and decision 0004 already makes stopping safe. The consequence is that a focus change takes effect in RAM terms only as running operations complete, which takes minutes at low hacking levels.
- **Stability.** A rule-driven change must persist for 30 s and respect a minimum focus dwell, which defaults to 5 minutes and is configurable. Player actions and progression events apply at once.
- **Budget authority without spending.** The Budget Manager authorises, records and revalidates commitments, but no 0.2.0 module spends money. Automated spending is off by default.
- **Per-game state.** Strategy configuration, objectives and decisions are stored per game installation (schema v2). The configuration of one game is never applied to another.
- **Templates, not generated text.** Explanations come from fixed templates over structured fields.

## Relation to earlier decisions

- Decision 0004 is kept in full. Its fail-closed disconnect behaviour is extended: on disconnect the engine suspends all modules and releases budget commitments, and it never completes objectives from stale data.
- 0.1.0 had the planner choose targets for money only. With no directive, the planner still behaves exactly as in 0.1.0, and the regression tests check this. With a directive it splits capacity by purpose.
- Nothing is superseded.

## Alternatives considered

- **Kill workers that serve the old emphasis.** Rejected for now, because it wastes progress and adds kill traffic. It could become an opt-in "apply immediately" action later.
- **A scoring or optimisation model instead of ordered rules.** Ordered rules were chosen because they are easy to explain and test, and because the specification asks for a deterministic, rule-based design. A weighted model can replace R1–R4 later behind the same directive.
- **Store strategy per pairing instead of per game installation.** Rejected because re-pairing (for example with `--new-key`) would lose the player's objectives.

## Consequences

- Strategy changes are visible immediately in the UI and the decision history, but take minutes to show in worker allocation early in a game.
- Unimplemented focuses and unsupported objective types are part of the vocabulary but cannot be acted on. They are always labelled as such.
- Later modules (servers, hacknet, programs, factions) plug into `ModuleCoordinator.Descriptors`, the Resource Coordinator and the Budget Manager, without changing the engine's public surface.
