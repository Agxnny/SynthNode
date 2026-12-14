# ns.formulas.hacknetNodes — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.hacknetNodes.moneyGainRate` | 0.00 | F — Formulas.exe; valid inputs | Money gain rate — model validation |
| `ns.formulas.hacknetNodes.levelUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Level upgrade cost — model validation |
| `ns.formulas.hacknetNodes.ramUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Ram upgrade cost — model validation |
| `ns.formulas.hacknetNodes.coreUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Core upgrade cost — model validation |
| `ns.formulas.hacknetNodes.hacknetNodeCost` | 0.00 | F — Formulas.exe; valid inputs | Hacknet node cost — model validation |
| `ns.formulas.hacknetNodes.constants` | 0.00 | F — Formulas.exe; valid inputs | Constants — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.hacknetNodes.moneyGainRate`: `moneyGainRate(level: number, ram: number, cores: number, mult?: number): number`
- `ns.formulas.hacknetNodes.levelUpgradeCost`: `levelUpgradeCost(startingLevel: number, extraLevels?: number, costMult?: number): number`
- `ns.formulas.hacknetNodes.ramUpgradeCost`: `ramUpgradeCost(startingRam: number, extraLevels?: number, costMult?: number): number`
- `ns.formulas.hacknetNodes.coreUpgradeCost`: `coreUpgradeCost(startingCore: number, extraCores?: number, costMult?: number): number`
- `ns.formulas.hacknetNodes.hacknetNodeCost`: `hacknetNodeCost(n: number, mult?: number): number`
- `ns.formulas.hacknetNodes.constants`: `constants(): HacknetNodeConstants`
