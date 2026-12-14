# ns.formulas.work — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.formulas.work.crimeSuccessChance` | 0.00 | F — Formulas.exe; valid inputs | Crime success chance — model validation |
| `ns.formulas.work.crimeGains` | 0.00 | F — Formulas.exe; valid inputs | Crime gains — model validation |
| `ns.formulas.work.gymGains` | 0.00 | F — Formulas.exe; valid inputs | Gym gains — model validation |
| `ns.formulas.work.universityGains` | 0.00 | F — Formulas.exe; valid inputs | University gains — model validation |
| `ns.formulas.work.factionGains` | 0.00 | F — Formulas.exe; valid inputs | Faction gains — model validation |
| `ns.formulas.work.companyGains` | 0.00 | F — Formulas.exe; valid inputs | Company gains — model validation |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.formulas.work.crimeSuccessChance`: `crimeSuccessChance(person: Person, crimeType: CrimeType): number`
- `ns.formulas.work.crimeGains`: `crimeGains(person: Person, crimeType: CrimeType): WorkStats`
- `ns.formulas.work.gymGains`: `gymGains(person: Person, gymType: GymType, locationName: LocationName): WorkStats`
- `ns.formulas.work.universityGains`: `universityGains(person: Person, classType: UniversityClassType, locationName: LocationName): WorkStats`
- `ns.formulas.work.factionGains`: `factionGains(person: Person, workType: FactionWorkType, favor: number): WorkStats`
- `ns.formulas.work.companyGains`: `companyGains(person: Person, companyName: CompanyName, workType: JobName, favor: number): WorkStats`
