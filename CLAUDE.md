# Implementation instructions

Read README, architecture, decisions and the current specification before changing code. GitHub is authoritative. The owner approves scope and architectural changes; ChatGPT prepares specifications; Claude implements and tests them.

- Do not silently change accepted requirements, protocols or component boundaries. Record conflicts and propose decisions.
- Implement only the requested scope; avoid speculative dependencies and unrelated refactors.
- Preserve local-first, free, open-source operation. No paid AI dependency.
- Keep Netscript workers small and API-specific; measure real game RAM, do not bypass progression or RAM enforcement.
- Use validated, typed, allowlisted commands scoped to the game. No arbitrary remote code or shell execution.
- Never commit credentials, pairing secrets, private telemetry or generated local state.
- Validate against actual supported Bitburner versions; do not invent API availability.
- Add tests for happy paths, failure paths, disconnects and resource limits as applicable.
- Report changed files, tests run, results, limitations and any deviations. Do not claim unrun tests passed.
- Preserve existing user scripts and avoid destructive deployment or reset actions without the required authorization.
- Use descriptive commits; do not invent phase or commit identifiers. Do not publish releases or change repository visibility without owner approval.

Framework choices remain provisional until approved. The first implementation is a communication feasibility prototype, not the finished product.
