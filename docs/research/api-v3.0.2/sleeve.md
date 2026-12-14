# ns.sleeve — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

Correction 2026-12-14: the gate is BitNode 10 or an **active** SF10 level (`canAccessBitNodeFeature(10)`, `src/NetscriptFunctions/Sleeve.ts:51-58` at v3.0.2), not an owned level. See [runtime boundary review §3](../RUNTIME_BOUNDARY_REVIEW.md#3-identified-inaccuracies-and-omissions).

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.sleeve.getNumSleeves` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get num sleeves — sleeve module |
| `ns.sleeve.setToIdle` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to idle — sleeve module |
| `ns.sleeve.setToShockRecovery` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to shock recovery — sleeve module |
| `ns.sleeve.setToSynchronize` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to synchronize — sleeve module |
| `ns.sleeve.setToCommitCrime` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to commit crime — sleeve module |
| `ns.sleeve.setToUniversityCourse` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to university course — sleeve module |
| `ns.sleeve.travel` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Travel — sleeve module |
| `ns.sleeve.setToCompanyWork` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to company work — sleeve module |
| `ns.sleeve.setToFactionWork` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to faction work — sleeve module |
| `ns.sleeve.setToGymWorkout` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to gym workout — sleeve module |
| `ns.sleeve.getTask` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get task — sleeve module |
| `ns.sleeve.getSleeve` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve — sleeve module |
| `ns.sleeve.getSleeveAugmentations` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve augmentations — sleeve module |
| `ns.sleeve.getSleevePurchasableAugs` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve purchasable augs — sleeve module |
| `ns.sleeve.purchaseSleeveAug` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Purchase sleeve aug — sleeve module |
| `ns.sleeve.setToBladeburnerAction` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Set to bladeburner action — sleeve module |
| `ns.sleeve.getSleeveAugmentationPrice` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve augmentation price — sleeve module |
| `ns.sleeve.getSleeveAugmentationRepReq` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve augmentation rep req — sleeve module |
| `ns.sleeve.purchaseSleeve` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Purchase sleeve — sleeve module |
| `ns.sleeve.upgradeMemory` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Upgrade memory — sleeve module |
| `ns.sleeve.getSleeveCost` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get sleeve cost — sleeve module |
| `ns.sleeve.getMemoryUpgradeCost` | 4.00 | P10 — BN10 or active SF10; task/purchase/memory restrictions | Get memory upgrade cost — sleeve module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.sleeve.getNumSleeves`: `getNumSleeves(): number`
- `ns.sleeve.setToIdle`: `setToIdle(sleeveNumber: number): void`
- `ns.sleeve.setToShockRecovery`: `setToShockRecovery(sleeveNumber: number): boolean`
- `ns.sleeve.setToSynchronize`: `setToSynchronize(sleeveNumber: number): boolean`
- `ns.sleeve.setToCommitCrime`: `setToCommitCrime(sleeveNumber: number, crimeType: CrimeType): boolean`
- `ns.sleeve.setToUniversityCourse`: `setToUniversityCourse( sleeveNumber: number, universityName: UniversityLocationName, courseName: UniversityClassType, ): boolean`
- `ns.sleeve.travel`: `travel(sleeveNumber: number, city: CityName): boolean`
- `ns.sleeve.setToCompanyWork`: `setToCompanyWork(sleeveNumber: number, companyName: CompanyName): boolean`
- `ns.sleeve.setToFactionWork`: `setToFactionWork( sleeveNumber: number, factionName: FactionName, factionWorkType: FactionWorkType, ): boolean | undefined`
- `ns.sleeve.setToGymWorkout`: `setToGymWorkout(sleeveNumber: number, gymName: GymLocationName, stat: GymType): boolean`
- `ns.sleeve.getTask`: `getTask(sleeveNumber: number): SleeveTask | null`
- `ns.sleeve.getSleeve`: `getSleeve(sleeveNumber: number): SleevePerson`
- `ns.sleeve.getSleeveAugmentations`: `getSleeveAugmentations(sleeveNumber: number): string[]`
- `ns.sleeve.getSleevePurchasableAugs`: `getSleevePurchasableAugs(sleeveNumber: number): AugmentPair[]`
- `ns.sleeve.purchaseSleeveAug`: `purchaseSleeveAug(sleeveNumber: number, augName: string): boolean`
- `ns.sleeve.setToBladeburnerAction`: `setToBladeburnerAction( sleeveNumber: number, action: BladeburnerActionTypeForSleeve, contract?: BladeburnerContractName, ): boolean`
- `ns.sleeve.getSleeveAugmentationPrice`: `getSleeveAugmentationPrice(augName: string): number`
- `ns.sleeve.getSleeveAugmentationRepReq`: `getSleeveAugmentationRepReq(augName: string): number`
- `ns.sleeve.purchaseSleeve`: `purchaseSleeve(): Result`
- `ns.sleeve.upgradeMemory`: `upgradeMemory(sleeveNumber: number, amount: number): Result`
- `ns.sleeve.getSleeveCost`: `getSleeveCost(): number`
- `ns.sleeve.getMemoryUpgradeCost`: `getMemoryUpgradeCost(sleeveNumber: number, amount: number): number`
