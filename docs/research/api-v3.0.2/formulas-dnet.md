# ns.formulas.dnet — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.dnet.getAuthenticateTime` | 0.00 | F — Formulas.exe; valid inputs | Get authenticate time — model validation |
| `ns.formulas.dnet.getHeartbleedTime` | 0.00 | F — Formulas.exe; valid inputs | Get heartbleed time — model validation |
| `ns.formulas.dnet.getExpectedRamBlockRemoved` | 0.00 | F — Formulas.exe; valid inputs | Get expected ram block removed — model validation |
| `ns.formulas.dnet.getExpectedMigrationCharge` | 0.00 | F — Formulas.exe; valid inputs | Get expected migration charge — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.dnet.getAuthenticateTime`: `getAuthenticateTime( serverDetails: DarknetServerDetails, threads?: number, player?: Person, correctCharactersInPassword?: number, ): number`
- `ns.formulas.dnet.getHeartbleedTime`: `getHeartbleedTime(serverDetails: DarknetServerDetails, threads?: number, player?: Person): number`
- `ns.formulas.dnet.getExpectedRamBlockRemoved`: `getExpectedRamBlockRemoved(serverDetails: DarknetServerDetails, threads?: number, player?: Person): number`
- `ns.formulas.dnet.getExpectedMigrationCharge`: `getExpectedMigrationCharge(serverDetails: DarknetServerDetails, player: Person, threads?: number): number`
