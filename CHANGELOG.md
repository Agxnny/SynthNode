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
