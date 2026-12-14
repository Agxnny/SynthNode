# ns.formulas.hacking — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.hacking.hackChance` | 0.00 | F — Formulas.exe; valid inputs | Hack chance — model validation |
| `ns.formulas.hacking.hackExp` | 0.00 | F — Formulas.exe; valid inputs | Hack exp — model validation |
| `ns.formulas.hacking.hackPercent` | 0.00 | F — Formulas.exe; valid inputs | Hack percent — model validation |
| `ns.formulas.hacking.growPercent` | 0.00 | F — Formulas.exe; valid inputs | Grow percent — model validation |
| `ns.formulas.hacking.growThreads` | 0.00 | F — Formulas.exe; valid inputs | Grow threads — model validation |
| `ns.formulas.hacking.growAmount` | 0.00 | F — Formulas.exe; valid inputs | Grow amount — model validation |
| `ns.formulas.hacking.hackTime` | 0.00 | F — Formulas.exe; valid inputs | Hack time — model validation |
| `ns.formulas.hacking.growTime` | 0.00 | F — Formulas.exe; valid inputs | Grow time — model validation |
| `ns.formulas.hacking.weakenTime` | 0.00 | F — Formulas.exe; valid inputs | Weaken time — model validation |
| `ns.formulas.hacking.weakenEffect` | 0.00 | F — Formulas.exe; valid inputs | Weaken effect — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.hacking.hackChance`: `hackChance(server: Server, player: Person): number`
- `ns.formulas.hacking.hackExp`: `hackExp(server: Server, player: Person): number`
- `ns.formulas.hacking.hackPercent`: `hackPercent(server: Server, player: Person): number`
- `ns.formulas.hacking.growPercent`: `growPercent(server: Server, threads: number, player: Person, cores?: number): number`
- `ns.formulas.hacking.growThreads`: `growThreads(server: Server, player: Person, targetMoney: number, cores?: number): number`
- `ns.formulas.hacking.growAmount`: `growAmount(server: Server, player: Person, threads: number, cores?: number): number`
- `ns.formulas.hacking.hackTime`: `hackTime(server: Server, player: Person): number`
- `ns.formulas.hacking.growTime`: `growTime(server: Server, player: Person): number`
- `ns.formulas.hacking.weakenTime`: `weakenTime(server: Server, player: Person): number`
- `ns.formulas.hacking.weakenEffect`: `weakenEffect(threads: number, cores?: number): number`
