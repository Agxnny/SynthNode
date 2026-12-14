# ns.formulas.hacknetServers — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.hacknetServers.hashGainRate` | 0.00 | F — Formulas.exe; valid inputs | Hash gain rate — model validation |
| `ns.formulas.hacknetServers.levelUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Level upgrade cost — model validation |
| `ns.formulas.hacknetServers.ramUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Ram upgrade cost — model validation |
| `ns.formulas.hacknetServers.coreUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Core upgrade cost — model validation |
| `ns.formulas.hacknetServers.cacheUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Cache upgrade cost — model validation |
| `ns.formulas.hacknetServers.hashUpgradeCost` | 0.00 | F — Formulas.exe; valid inputs | Hash upgrade cost — model validation |
| `ns.formulas.hacknetServers.hacknetServerCost` | 0.00 | F — Formulas.exe; valid inputs | Hacknet server cost — model validation |
| `ns.formulas.hacknetServers.constants` | 0.00 | F — Formulas.exe; valid inputs | Constants — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.hacknetServers.hashGainRate`: `hashGainRate(level: number, ramUsed: number, maxRam: number, cores: number, mult?: number): number`
- `ns.formulas.hacknetServers.levelUpgradeCost`: `levelUpgradeCost(startingLevel: number, extraLevels?: number, costMult?: number): number`
- `ns.formulas.hacknetServers.ramUpgradeCost`: `ramUpgradeCost(startingRam: number, extraLevels?: number, costMult?: number): number`
- `ns.formulas.hacknetServers.coreUpgradeCost`: `coreUpgradeCost(startingCore: number, extraCores?: number, costMult?: number): number`
- `ns.formulas.hacknetServers.cacheUpgradeCost`: `cacheUpgradeCost(startingCache: number, extraCache?: number): number`
- `ns.formulas.hacknetServers.hashUpgradeCost`: `hashUpgradeCost(upgName: HacknetServerHashUpgrade, level: number): number`
- `ns.formulas.hacknetServers.hacknetServerCost`: `hacknetServerCost(n: number, mult?: number): number`
- `ns.formulas.hacknetServers.constants`: `constants(): HacknetServerConstants`
