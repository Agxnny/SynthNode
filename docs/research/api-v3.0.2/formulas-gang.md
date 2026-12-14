# ns.formulas.gang — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.gang.wantedPenalty` | 0.00 | F — Formulas.exe; valid inputs | Wanted penalty — model validation |
| `ns.formulas.gang.respectGain` | 0.00 | F — Formulas.exe; valid inputs | Respect gain — model validation |
| `ns.formulas.gang.reputationGain` | 0.00 | F — Formulas.exe; valid inputs | Reputation gain — model validation |
| `ns.formulas.gang.wantedLevelGain` | 0.00 | F — Formulas.exe; valid inputs | Wanted level gain — model validation |
| `ns.formulas.gang.moneyGain` | 0.00 | F — Formulas.exe; valid inputs | Money gain — model validation |
| `ns.formulas.gang.ascensionPointsGain` | 0.00 | F — Formulas.exe; valid inputs | Ascension points gain — model validation |
| `ns.formulas.gang.ascensionMultiplier` | 0.00 | F — Formulas.exe; valid inputs | Ascension multiplier — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.gang.wantedPenalty`: `wantedPenalty(gang: GangGenInfo): number`
- `ns.formulas.gang.respectGain`: `respectGain(gang: GangGenInfo, member: GangMemberInfo, task: GangTaskStats): number`
- `ns.formulas.gang.reputationGain`: `reputationGain( gang: GangGenInfo, member: GangMemberInfo, task: GangTaskStats, favor: number, factionRepMult: number, ): number`
- `ns.formulas.gang.wantedLevelGain`: `wantedLevelGain(gang: GangGenInfo, member: GangMemberInfo, task: GangTaskStats): number`
- `ns.formulas.gang.moneyGain`: `moneyGain(gang: GangGenInfo, member: GangMemberInfo, task: GangTaskStats): number`
- `ns.formulas.gang.ascensionPointsGain`: `ascensionPointsGain(exp: number): number`
- `ns.formulas.gang.ascensionMultiplier`: `ascensionMultiplier(points: number): number`
