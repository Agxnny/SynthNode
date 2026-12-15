# Changelog

## Unreleased
- Established repository structure, mission, MIT license and initial architecture documentation.
- Recorded communication research hypotheses and the initial validation roadmap.
- Added the communication feasibility prototype (`prototypes/communication-feasibility/`): .NET console host for the official Remote API and an authenticated runtime WebSocket, Netscript runtime configurations A and B, automated tests and live browser-game evidence. Findings in `docs/research/COMMUNICATION_FEASIBILITY_PROTOTYPE.md`.
- Added an independent runtime/desktop boundary review (`docs/research/RUNTIME_BOUNDARY_REVIEW.md`) with a responsibility matrix, per-system offloading review, live 3.0.2 experiments (`prototypes/runtime-boundary-experiments/`) and proposed decisions D1–D11 (not accepted). Corrected the Sleeve API gate (active SF10, not owned) in existing research.
- Added the integrated desktop and runtime prototype 0.1.0 (not released):
  - .NET 10 / Avalonia desktop with onboarding and seven pages.
  - Protocol v1 with key-based mutual authentication.
  - Deployment service with SHA-256 verification and ownership records.
  - 3.40 GB persistent kernel with probes, a root agent and finite workers.
  - Capability registry, resource ledger, and a basic hacking strategy.
  - Optional in-game status panel; SQLite persistence; DPAPI credential storage.
  - Per-user Inno Setup installer built in CI.
  - Node and .NET automated tests and a live browser-game harness.
- Proposed decision 0004 (integrated prototype runtime model). No release has been published.
- Added strategic intelligence and coordination (0.2.0, not released):
  - A deterministic, rule-based strategy engine with Autonomous, Directed and Manual control modes, stability rules and template explanations ([STRATEGY.md](docs/architecture/STRATEGY.md)).
  - The 20-category focus vocabulary with computed availability; primary and secondary priorities.
  - Measurable objectives and an ordered objective queue, measured against game telemetry and stored per game installation.
  - A module coordinator for network discovery, root management and basic hacking, with per-game enablement and priorities.
  - A Budget Manager (reserves, permissions, limits, commitments, authorisation; no spending) and a Resource Coordinator on top of the resource ledger.
  - The hacking planner splits capacity between money and experience operations according to the strategic focus.
  - Decision history in the Strategy page and in Activity; schema v2 migration.
  - Desktop: an Overview strategy card, a Strategy page and module controls on the Automation page.
  - `p-state` also reports hacking experience (RAM unchanged at 2.20 GB). Runtime and desktop version 0.2.0.
- Proposed decision 0005 (strategic coordination layer).
- Added a manual in-app update check (Settings → Updates and the sidebar): finds the newest GitHub release (pre-releases included by default, or stable only), downloads the Windows installer over HTTPS from GitHub only, verifies its size and SHA-256 against the release's `.sha256` file and GitHub's digest, re-verifies it before starting it, and closes SynthNode so it can be updated. No background checks. See [UPDATING.md](docs/user/UPDATING.md).
- Automatic releases: every change merged to `main` is released as a GitHub pre-release with the Windows installer attached, after the automated tests pass. Versions continue the patch series from the latest tag (`v0.2.1`, `v0.2.2`, …) unless `Directory.Build.props` starts a new line. See [RELEASES.md](docs/development/RELEASES.md).
