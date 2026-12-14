# ns.gang — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.gang.createGang` | 1.00 | P2 — gang eligibility/faction/karma | Create gang — gang module |
| `ns.gang.inGang` | 0.00 | D — membership probe | In gang — gang module |
| `ns.gang.getMemberNames` | 1.00 | G — existing gang or catalog exception | Get member names — gang module |
| `ns.gang.renameMember` | 0.00 | G — existing gang or catalog exception | Rename member — gang module |
| `ns.gang.getGangInformation` | 2.00 | G — existing gang or catalog exception | Get gang information — gang module |
| `ns.gang.getAllGangInformation` | 2.00 | G — existing gang or catalog exception | Get all gang information — gang module |
| `ns.gang.getMemberInformation` | 2.00 | G — existing gang or catalog exception | Get member information — gang module |
| `ns.gang.canRecruitMember` | 1.00 | G — existing gang or catalog exception | Can recruit member — gang module |
| `ns.gang.getRecruitsAvailable` | 1.00 | G — existing gang or catalog exception | Get recruits available — gang module |
| `ns.gang.respectForNextRecruit` | 1.00 | G — existing gang or catalog exception | Respect for next recruit — gang module |
| `ns.gang.recruitMember` | 2.00 | G — existing gang or catalog exception | Recruit member — gang module |
| `ns.gang.getTaskNames` | 0.00 | G — existing gang or catalog exception | Get task names — gang module |
| `ns.gang.getTaskStats` | 1.00 | G — existing gang or catalog exception | Get task stats — gang module |
| `ns.gang.setMemberTask` | 2.00 | G — existing gang or catalog exception | Set member task — gang module |
| `ns.gang.getEquipmentNames` | 0.00 | G — existing gang or catalog exception | Get equipment names — gang module |
| `ns.gang.getEquipmentCost` | 2.00 | G — existing gang or catalog exception | Get equipment cost — gang module |
| `ns.gang.getEquipmentType` | 2.00 | G — existing gang or catalog exception | Get equipment type — gang module |
| `ns.gang.getEquipmentStats` | 2.00 | G — existing gang or catalog exception | Get equipment stats — gang module |
| `ns.gang.purchaseEquipment` | 4.00 | G — existing gang or catalog exception | Purchase equipment — gang module |
| `ns.gang.ascendMember` | 4.00 | G — existing gang or catalog exception | Ascend member — gang module |
| `ns.gang.getAscensionResult` | 2.00 | G — existing gang or catalog exception | Get ascension result — gang module |
| `ns.gang.getInstallResult` | 2.00 | G — existing gang or catalog exception | Get install result — gang module |
| `ns.gang.setTerritoryWarfare` | 2.00 | G — existing gang or catalog exception | Set territory warfare — gang module |
| `ns.gang.getChanceToWinClash` | 4.00 | G — existing gang or catalog exception | Get chance to win clash — gang module |
| `ns.gang.getBonusTime` | 0.00 | G — existing gang or catalog exception | Get bonus time — gang module |
| `ns.gang.nextUpdate` | 0.00 | G — existing gang or catalog exception | Wait for subsystem update; cycle-aware scheduling |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.gang.createGang`: `createGang(faction: FactionName): boolean`
- `ns.gang.inGang`: `inGang(): boolean`
- `ns.gang.getMemberNames`: `getMemberNames(): string[]`
- `ns.gang.renameMember`: `renameMember(memberName: string, newName: string): boolean`
- `ns.gang.getGangInformation`: `getGangInformation(): GangGenInfo`
- `ns.gang.getAllGangInformation`: `getAllGangInformation(): Record<string, GangOtherInfoObject>`
- `ns.gang.getMemberInformation`: `getMemberInformation(name: string): GangMemberInfo`
- `ns.gang.canRecruitMember`: `canRecruitMember(): boolean`
- `ns.gang.getRecruitsAvailable`: `getRecruitsAvailable(): number`
- `ns.gang.respectForNextRecruit`: `respectForNextRecruit(): number`
- `ns.gang.recruitMember`: `recruitMember(name: string): boolean`
- `ns.gang.getTaskNames`: `getTaskNames(): GangTaskName[]`
- `ns.gang.getTaskStats`: `getTaskStats(taskName: GangTaskName): GangTaskStats`
- `ns.gang.setMemberTask`: `setMemberTask(memberName: string, taskName: GangTaskName): boolean`
- `ns.gang.getEquipmentNames`: `getEquipmentNames(): GangMemberUpgradeName[]`
- `ns.gang.getEquipmentCost`: `getEquipmentCost(equipName: GangMemberUpgradeName): number`
- `ns.gang.getEquipmentType`: `getEquipmentType(equipName: GangMemberUpgradeName): string`
- `ns.gang.getEquipmentStats`: `getEquipmentStats(equipName: GangMemberUpgradeName): EquipmentStats`
- `ns.gang.purchaseEquipment`: `purchaseEquipment(memberName: string, equipName: GangMemberUpgradeName): boolean`
- `ns.gang.ascendMember`: `ascendMember(memberName: string): GangMemberAscension | undefined`
- `ns.gang.getAscensionResult`: `getAscensionResult(memberName: string): GangMemberAscension | undefined`
- `ns.gang.getInstallResult`: `getInstallResult(memberName: string): GangMemberInstall | undefined`
- `ns.gang.setTerritoryWarfare`: `setTerritoryWarfare(engage: boolean): void`
- `ns.gang.getChanceToWinClash`: `getChanceToWinClash(gangName: string): number`
- `ns.gang.getBonusTime`: `getBonusTime(): number`
- `ns.gang.nextUpdate`: `nextUpdate(): Promise<number>`
