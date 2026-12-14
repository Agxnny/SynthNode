# ns.formulas.skills — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.skills.calculateSkill` | 0.00 | F — Formulas.exe; valid inputs | Calculate skill — model validation |
| `ns.formulas.skills.calculateExp` | 0.00 | F — Formulas.exe; valid inputs | Calculate exp — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.skills.calculateSkill`: `calculateSkill(exp: number, skillMult?: number): number`
- `ns.formulas.skills.calculateExp`: `calculateExp(skill: number, skillMult?: number): number`
