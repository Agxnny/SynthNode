# ns.cloud — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.cloud.getServerLimit` | 0.05 | E — limits, funds, valid server/RAM | Get server limit — cloud module |
| `ns.cloud.getRamLimit` | 0.05 | E — limits, funds, valid server/RAM | Get ram limit — cloud module |
| `ns.cloud.getServerCost` | 0.25 | E — limits, funds, valid server/RAM | Get server cost — cloud module |
| `ns.cloud.getServerUpgradeCost` | 0.10 | E — limits, funds, valid server/RAM | Get server upgrade cost — cloud module |
| `ns.cloud.getServerNames` | 1.05 | E — limits, funds, valid server/RAM | List purchased servers |
| `ns.cloud.upgradeServer` | 0.25 | E — limits, funds, valid server/RAM | Upgrade server — cloud module |
| `ns.cloud.renameServer` | 0.00 | E — limits, funds, valid server/RAM | Rename server — cloud module |
| `ns.cloud.purchaseServer` | 2.25 | E — limits, funds, valid server/RAM | Purchase server — cloud module |
| `ns.cloud.deleteServer` | 2.25 | E — limits, funds, valid server/RAM | Delete server — cloud module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.cloud.getServerLimit`: `getServerLimit(): number`
- `ns.cloud.getRamLimit`: `getRamLimit(): number`
- `ns.cloud.getServerCost`: `getServerCost(ram: number): number`
- `ns.cloud.getServerUpgradeCost`: `getServerUpgradeCost(host: string, ram: number): number`
- `ns.cloud.getServerNames`: `getServerNames(returnOpts?: HostReturnOptions): string[]`
- `ns.cloud.upgradeServer`: `upgradeServer(host: string, ram: number): boolean`
- `ns.cloud.renameServer`: `renameServer(hostname: string, newName: string): boolean`
- `ns.cloud.purchaseServer`: `purchaseServer(hostname: string, ram: number): string`
- `ns.cloud.deleteServer`: `deleteServer(host: string): boolean`
