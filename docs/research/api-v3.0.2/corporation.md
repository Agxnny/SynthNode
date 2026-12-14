# ns.corporation — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.corporation.hasCorporation` | 0.00 | D — discovery/constants | Has corporation — corporation module |
| `ns.corporation.canCreateCorporation` | 0.00 | D — discovery/constants | Can create corporation — corporation module |
| `ns.corporation.createCorporation` | 20.00 | P3 — eligibility/funding/restrictions | Create corporation — corporation module |
| `ns.corporation.hasUnlock` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Has unlock — corporation module |
| `ns.corporation.getUnlockCost` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get unlock cost — corporation module |
| `ns.corporation.getUpgradeLevel` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get upgrade level — corporation module |
| `ns.corporation.getUpgradeLevelCost` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get upgrade level cost — corporation module |
| `ns.corporation.getInvestmentOffer` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get investment offer — corporation module |
| `ns.corporation.getConstants` | 0.00 | D — discovery/constants | Get constants — corporation module |
| `ns.corporation.getIndustryData` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get industry data — corporation module |
| `ns.corporation.getMaterialData` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get material data — corporation module |
| `ns.corporation.acceptInvestmentOffer` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Accept investment offer — corporation module |
| `ns.corporation.goPublic` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Go public — corporation module |
| `ns.corporation.bribe` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Bribe — corporation module |
| `ns.corporation.getCorporation` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get corporation — corporation module |
| `ns.corporation.getDivision` | 10.00 | C — ownership or catalog exception; funds/unlocks/research | Get division — corporation module |
| `ns.corporation.expandIndustry` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Expand industry — corporation module |
| `ns.corporation.expandCity` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Expand city — corporation module |
| `ns.corporation.purchaseUnlock` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Purchase unlock — corporation module |
| `ns.corporation.levelUpgrade` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Level upgrade — corporation module |
| `ns.corporation.issueDividends` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Issue dividends — corporation module |
| `ns.corporation.issueNewShares` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Issue new shares — corporation module |
| `ns.corporation.buyBackShares` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Buy back shares — corporation module |
| `ns.corporation.sellShares` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Sell shares — corporation module |
| `ns.corporation.getBonusTime` | 0.00 | C — ownership or catalog exception; funds/unlocks/research | Get bonus time — corporation module |
| `ns.corporation.nextUpdate` | 0.00 | C — ownership or catalog exception; funds/unlocks/research | Wait for subsystem update; cycle-aware scheduling |
| `ns.corporation.sellDivision` | 20.00 | C — ownership or catalog exception; funds/unlocks/research | Sell division — corporation module |
| `ns.corporation.sellMaterial` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Sell material — corporation module |
| `ns.corporation.sellProduct` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Sell product — corporation module |
| `ns.corporation.discontinueProduct` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Discontinue product — corporation module |
| `ns.corporation.setSmartSupply` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set smart supply — corporation module |
| `ns.corporation.setSmartSupplyOption` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set smart supply option — corporation module |
| `ns.corporation.buyMaterial` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Buy material — corporation module |
| `ns.corporation.bulkPurchase` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Bulk purchase — corporation module |
| `ns.corporation.getWarehouse` | 10.00 | CW — corporation + Warehouse API; further unlocks possible | Get warehouse — corporation module |
| `ns.corporation.getProduct` | 10.00 | CW — corporation + Warehouse API; further unlocks possible | Get product — corporation module |
| `ns.corporation.getMaterial` | 10.00 | CW — corporation + Warehouse API; further unlocks possible | Get material — corporation module |
| `ns.corporation.setMaterialMarketTA1` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set material market ta1 — corporation module |
| `ns.corporation.setMaterialMarketTA2` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set material market ta2 — corporation module |
| `ns.corporation.setProductMarketTA1` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set product market ta1 — corporation module |
| `ns.corporation.setProductMarketTA2` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Set product market ta2 — corporation module |
| `ns.corporation.exportMaterial` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Export material — corporation module |
| `ns.corporation.cancelExportMaterial` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Cancel export material — corporation module |
| `ns.corporation.purchaseWarehouse` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Purchase warehouse — corporation module |
| `ns.corporation.upgradeWarehouse` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Upgrade warehouse — corporation module |
| `ns.corporation.makeProduct` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Make product — corporation module |
| `ns.corporation.limitMaterialProduction` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Limit material production — corporation module |
| `ns.corporation.limitProductProduction` | 20.00 | CW — corporation + Warehouse API; further unlocks possible | Limit product production — corporation module |
| `ns.corporation.getUpgradeWarehouseCost` | 10.00 | CW — corporation + Warehouse API; further unlocks possible | Get upgrade warehouse cost — corporation module |
| `ns.corporation.hasWarehouse` | 10.00 | CW — corporation + Warehouse API; further unlocks possible | Has warehouse — corporation module |
| `ns.corporation.hireEmployee` | 20.00 | CO — corporation + Office API; further unlocks possible | Hire employee — corporation module |
| `ns.corporation.upgradeOfficeSize` | 20.00 | CO — corporation + Office API; further unlocks possible | Upgrade office size — corporation module |
| `ns.corporation.throwParty` | 20.00 | CO — corporation + Office API; further unlocks possible | Throw party — corporation module |
| `ns.corporation.buyTea` | 20.00 | CO — corporation + Office API; further unlocks possible | Buy tea — corporation module |
| `ns.corporation.hireAdVert` | 20.00 | CO — corporation + Office API; further unlocks possible | Hire ad vert — corporation module |
| `ns.corporation.research` | 20.00 | CO — corporation + Office API; further unlocks possible | Research — corporation module |
| `ns.corporation.getOffice` | 10.00 | CO — corporation + Office API; further unlocks possible | Get office — corporation module |
| `ns.corporation.getHireAdVertCost` | 10.00 | CO — corporation + Office API; further unlocks possible | Get hire ad vert cost — corporation module |
| `ns.corporation.getHireAdVertCount` | 10.00 | CO — corporation + Office API; further unlocks possible | Get hire ad vert count — corporation module |
| `ns.corporation.getResearchCost` | 10.00 | CO — corporation + Office API; further unlocks possible | Get research cost — corporation module |
| `ns.corporation.hasResearched` | 10.00 | CO — corporation + Office API; further unlocks possible | Has researched — corporation module |
| `ns.corporation.setJobAssignment` | 20.00 | CO — corporation + Office API; further unlocks possible | Set job assignment — corporation module |
| `ns.corporation.getOfficeSizeUpgradeCost` | 10.00 | CO — corporation + Office API; further unlocks possible | Get office size upgrade cost — corporation module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.corporation.hasCorporation`: `hasCorporation(): boolean`
- `ns.corporation.canCreateCorporation`: `canCreateCorporation(selfFund: boolean): CreatingCorporationCheckResult`
- `ns.corporation.createCorporation`: `createCorporation(corporationName: string, selfFund?: boolean): boolean`
- `ns.corporation.hasUnlock`: `hasUnlock(upgradeName: CorpUnlockName): boolean`
- `ns.corporation.getUnlockCost`: `getUnlockCost(upgradeName: CorpUnlockName): number`
- `ns.corporation.getUpgradeLevel`: `getUpgradeLevel(upgradeName: CorpUpgradeName): number`
- `ns.corporation.getUpgradeLevelCost`: `getUpgradeLevelCost(upgradeName: CorpUpgradeName): number`
- `ns.corporation.getInvestmentOffer`: `getInvestmentOffer(): InvestmentOffer`
- `ns.corporation.getConstants`: `getConstants(): CorpConstants`
- `ns.corporation.getIndustryData`: `getIndustryData(industryName: CorpIndustryName): CorpIndustryData`
- `ns.corporation.getMaterialData`: `getMaterialData(materialName: CorpMaterialName): CorpMaterialConstantData`
- `ns.corporation.acceptInvestmentOffer`: `acceptInvestmentOffer(): boolean`
- `ns.corporation.goPublic`: `goPublic(numShares: number): boolean`
- `ns.corporation.bribe`: `bribe(factionName: FactionName, amountCash: number): boolean`
- `ns.corporation.getCorporation`: `getCorporation(): CorporationInfo`
- `ns.corporation.getDivision`: `getDivision(divisionName: string): Division`
- `ns.corporation.expandIndustry`: `expandIndustry(industryType: CorpIndustryName, divisionName: string): void`
- `ns.corporation.expandCity`: `expandCity(divisionName: string, city: CityName): void`
- `ns.corporation.purchaseUnlock`: `purchaseUnlock(upgradeName: CorpUnlockName): void`
- `ns.corporation.levelUpgrade`: `levelUpgrade(upgradeName: CorpUpgradeName): void`
- `ns.corporation.issueDividends`: `issueDividends(rate: number): void`
- `ns.corporation.issueNewShares`: `issueNewShares(amount?: number): number`
- `ns.corporation.buyBackShares`: `buyBackShares(amount: number): void`
- `ns.corporation.sellShares`: `sellShares(amount: number): void`
- `ns.corporation.getBonusTime`: `getBonusTime(): number`
- `ns.corporation.nextUpdate`: `nextUpdate(): Promise<CorpStateName>`
- `ns.corporation.sellDivision`: `sellDivision(divisionName: string): void`
- `ns.corporation.sellMaterial`: `sellMaterial(divisionName: string, city: CityName, materialName: CorpMaterialName, amt: string, price: string): void`
- `ns.corporation.sellProduct`: `sellProduct( divisionName: string, city: CityName, productName: string, amt: string, price: string, all: boolean, ): void`
- `ns.corporation.discontinueProduct`: `discontinueProduct(divisionName: string, productName: string): void`
- `ns.corporation.setSmartSupply`: `setSmartSupply(divisionName: string, city: CityName, enabled: boolean): void`
- `ns.corporation.setSmartSupplyOption`: `setSmartSupplyOption( divisionName: string, city: CityName, materialName: CorpMaterialName, option: CorpSmartSupplyOption, ): void`
- `ns.corporation.buyMaterial`: `buyMaterial(divisionName: string, city: CityName, materialName: CorpMaterialName, amt: number): void`
- `ns.corporation.bulkPurchase`: `bulkPurchase(divisionName: string, city: CityName, materialName: CorpMaterialName, amt: number): void`
- `ns.corporation.getWarehouse`: `getWarehouse(divisionName: string, city: CityName): Warehouse`
- `ns.corporation.getProduct`: `getProduct(divisionName: string, cityName: CityName, productName: string): Product`
- `ns.corporation.getMaterial`: `getMaterial(divisionName: string, city: CityName, materialName: CorpMaterialName): Material`
- `ns.corporation.setMaterialMarketTA1`: `setMaterialMarketTA1(divisionName: string, city: CityName, materialName: CorpMaterialName, on: boolean): void`
- `ns.corporation.setMaterialMarketTA2`: `setMaterialMarketTA2(divisionName: string, city: CityName, materialName: CorpMaterialName, on: boolean): void`
- `ns.corporation.setProductMarketTA1`: `setProductMarketTA1(divisionName: string, productName: string, on: boolean): void`
- `ns.corporation.setProductMarketTA2`: `setProductMarketTA2(divisionName: string, productName: string, on: boolean): void`
- `ns.corporation.exportMaterial`: `exportMaterial( sourceDivision: string, sourceCity: CityName, targetDivision: string, targetCity: CityName, materialName: CorpMaterialName, amt: number | string, ): void`
- `ns.corporation.cancelExportMaterial`: `cancelExportMaterial( sourceDivision: string, sourceCity: CityName, targetDivision: string, targetCity: CityName, materialName: CorpMaterialName, ): void`
- `ns.corporation.purchaseWarehouse`: `purchaseWarehouse(divisionName: string, city: CityName): void`
- `ns.corporation.upgradeWarehouse`: `upgradeWarehouse(divisionName: string, city: CityName, amt?: number): void`
- `ns.corporation.makeProduct`: `makeProduct( divisionName: string, city: CityName, productName: string, designInvest: number, marketingInvest: number, ): void`
- `ns.corporation.limitMaterialProduction`: `limitMaterialProduction(divisionName: string, city: CityName, materialName: CorpMaterialName, qty: number): void`
- `ns.corporation.limitProductProduction`: `limitProductProduction(divisionName: string, city: CityName, productName: string, qty: number): void`
- `ns.corporation.getUpgradeWarehouseCost`: `getUpgradeWarehouseCost(divisionName: string, city: CityName, amt?: number): number`
- `ns.corporation.hasWarehouse`: `hasWarehouse(divisionName: string, city: CityName): boolean`
- `ns.corporation.hireEmployee`: `hireEmployee(divisionName: string, city: CityName, employeePosition?: CorpEmployeePosition): boolean`
- `ns.corporation.upgradeOfficeSize`: `upgradeOfficeSize(divisionName: string, city: CityName, size: number): void`
- `ns.corporation.throwParty`: `throwParty(divisionName: string, city: CityName, costPerEmployee: number): number`
- `ns.corporation.buyTea`: `buyTea(divisionName: string, city: CityName): boolean`
- `ns.corporation.hireAdVert`: `hireAdVert(divisionName: string): void`
- `ns.corporation.research`: `research(divisionName: string, researchName: CorpResearchName): void`
- `ns.corporation.getOffice`: `getOffice(divisionName: string, city: CityName): Office`
- `ns.corporation.getHireAdVertCost`: `getHireAdVertCost(divisionName: string): number`
- `ns.corporation.getHireAdVertCount`: `getHireAdVertCount(divisionName: string): number`
- `ns.corporation.getResearchCost`: `getResearchCost(divisionName: string, researchName: CorpResearchName): number`
- `ns.corporation.hasResearched`: `hasResearched(divisionName: string, researchName: CorpResearchName): boolean`
- `ns.corporation.setJobAssignment`: `setJobAssignment( divisionName: string, city: CityName, job: Exclude<CorpEmployeePosition, "Unassigned">, amount: number, ): boolean`
- `ns.corporation.getOfficeSizeUpgradeCost`: `getOfficeSizeUpgradeCost(divisionName: string, city: CityName, size: number): number`
