# Development workflow

The owner sets requirements, approves decisions and performs acceptance testing. ChatGPT researches, designs, documents and drafts implementation specifications. Claude implements, refactors and tests. GitHub is the source of truth.

For each task: inspect current repository; agree requirements and acceptance criteria; write specification; implement focused changes; record tests and deviations; review architecture; owner accepts or requests revisions. Update decisions and changelog when appropriate.

Keep specifications in docs/specifications, experiments in prototypes and reusable code in src. Distinguish proposed decisions from accepted decisions and measured findings from assumptions. No credentials or personal game data in commits.

Every change merged to `main` is released automatically as a pre-release; the version rules are in [RELEASES.md](RELEASES.md). The branching policy is not yet finalized. Coordinate work to avoid overlapping changes; never force-push shared history. Public release and repository visibility changes require owner approval.
