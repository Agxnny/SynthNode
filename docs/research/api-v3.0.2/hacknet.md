# ns.hacknet — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.hacknet.numNodes` | 0.50 | E — ordinary Hacknet; valid node/funds | Num nodes — hacknet module |
| `ns.hacknet.purchaseNode` | 0.50 | E — ordinary Hacknet; valid node/funds | Purchase node — hacknet module |
| `ns.hacknet.getPurchaseNodeCost` | 0.50 | E — ordinary Hacknet; valid node/funds | Get purchase node cost — hacknet module |
| `ns.hacknet.getNodeStats` | 0.50 | E — ordinary Hacknet; valid node/funds | Hacknet statistics for ROI |
| `ns.hacknet.upgradeLevel` | 0.50 | E — ordinary Hacknet; valid node/funds | Upgrade level — hacknet module |
| `ns.hacknet.upgradeRam` | 0.50 | E — ordinary Hacknet; valid node/funds | Upgrade ram — hacknet module |
| `ns.hacknet.upgradeCore` | 0.50 | E — ordinary Hacknet; valid node/funds | Upgrade core — hacknet module |
| `ns.hacknet.upgradeCache` | 0.50 | H — server/hash mode; sentinel values possible | Upgrade cache — hacknet module |
| `ns.hacknet.getLevelUpgradeCost` | 0.50 | E — ordinary Hacknet; valid node/funds | Get level upgrade cost — hacknet module |
| `ns.hacknet.getRamUpgradeCost` | 0.50 | E — ordinary Hacknet; valid node/funds | Get ram upgrade cost — hacknet module |
| `ns.hacknet.getCoreUpgradeCost` | 0.50 | E — ordinary Hacknet; valid node/funds | Get core upgrade cost — hacknet module |
| `ns.hacknet.getCacheUpgradeCost` | 0.50 | H — server/hash mode; sentinel values possible | Get cache upgrade cost — hacknet module |
| `ns.hacknet.numHashes` | 0.50 | H — server/hash mode; sentinel values possible | Num hashes — hacknet module |
| `ns.hacknet.hashCost` | 0.50 | E — ordinary Hacknet; valid node/funds | Hash cost — hacknet module |
| `ns.hacknet.spendHashes` | 0.50 | H — server/hash mode; sentinel values possible | Spend hashes — hacknet module |
| `ns.hacknet.maxNumNodes` | 0.50 | E — ordinary Hacknet; valid node/funds | Max num nodes — hacknet module |
| `ns.hacknet.hashCapacity` | 0.50 | E — ordinary Hacknet; valid node/funds | Hash capacity — hacknet module |
| `ns.hacknet.getHashUpgrades` | 0.00 | H — server/hash mode; sentinel values possible | Get hash upgrades — hacknet module |
| `ns.hacknet.getHashUpgradeLevel` | 0.50 | H — server/hash mode; sentinel values possible | Get hash upgrade level — hacknet module |
| `ns.hacknet.getStudyMult` | 0.50 | H — server/hash mode; sentinel values possible | Get study mult — hacknet module |
| `ns.hacknet.getTrainingMult` | 0.50 | H — server/hash mode; sentinel values possible | Get training mult — hacknet module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.hacknet.numNodes`: `numNodes(): number`
- `ns.hacknet.purchaseNode`: `purchaseNode(): number`
- `ns.hacknet.getPurchaseNodeCost`: `getPurchaseNodeCost(): number`
- `ns.hacknet.getNodeStats`: `getNodeStats(index: number): NodeStats`
- `ns.hacknet.upgradeLevel`: `upgradeLevel(index: number, n?: number): boolean`
- `ns.hacknet.upgradeRam`: `upgradeRam(index: number, n?: number): boolean`
- `ns.hacknet.upgradeCore`: `upgradeCore(index: number, n?: number): boolean`
- `ns.hacknet.upgradeCache`: `upgradeCache(index: number, n?: number): boolean`
- `ns.hacknet.getLevelUpgradeCost`: `getLevelUpgradeCost(index: number, n?: number): number`
- `ns.hacknet.getRamUpgradeCost`: `getRamUpgradeCost(index: number, n?: number): number`
- `ns.hacknet.getCoreUpgradeCost`: `getCoreUpgradeCost(index: number, n?: number): number`
- `ns.hacknet.getCacheUpgradeCost`: `getCacheUpgradeCost(index: number, n?: number): number`
- `ns.hacknet.numHashes`: `numHashes(): number`
- `ns.hacknet.hashCost`: `hashCost(upgName: HacknetServerHashUpgrade, count?: number): number`
- `ns.hacknet.spendHashes`: `spendHashes(upgName: HacknetServerHashUpgrade, upgTarget?: string, count?: number): boolean`
- `ns.hacknet.maxNumNodes`: `maxNumNodes(): number`
- `ns.hacknet.hashCapacity`: `hashCapacity(): number`
- `ns.hacknet.getHashUpgrades`: `getHashUpgrades(): HacknetServerHashUpgrade[]`
- `ns.hacknet.getHashUpgradeLevel`: `getHashUpgradeLevel(upgName: HacknetServerHashUpgrade): number`
- `ns.hacknet.getStudyMult`: `getStudyMult(): number`
- `ns.hacknet.getTrainingMult`: `getTrainingMult(): number`
