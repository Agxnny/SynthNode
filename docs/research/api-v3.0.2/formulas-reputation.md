# ns.formulas.reputation — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.reputation.calculateFavorToRep` | 0.00 | F — Formulas.exe; valid inputs | Calculate favor to rep — model validation |
| `ns.formulas.reputation.calculateRepToFavor` | 0.00 | F — Formulas.exe; valid inputs | Calculate rep to favor — model validation |
| `ns.formulas.reputation.repFromDonation` | 0.00 | F — Formulas.exe; valid inputs | Rep from donation — model validation |
| `ns.formulas.reputation.donationForRep` | 0.00 | F — Formulas.exe; valid inputs | Donation for rep — model validation |
| `ns.formulas.reputation.sharePower` | 0.00 | F — Formulas.exe; valid inputs | Share power — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.reputation.calculateFavorToRep`: `calculateFavorToRep(favor: number): number`
- `ns.formulas.reputation.calculateRepToFavor`: `calculateRepToFavor(rep: number): number`
- `ns.formulas.reputation.repFromDonation`: `repFromDonation(amount: number, player: Person): number`
- `ns.formulas.reputation.donationForRep`: `donationForRep(reputation: number, player: Person): number`
- `ns.formulas.reputation.sharePower`: `sharePower(threads: number, cpuCores?: number): number`
