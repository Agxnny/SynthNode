# ns.stock — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.stock.getConstants` | 0.00 | D — discovery/constants | Get constants — stock module |
| `ns.stock.hasWseAccount` | 0.05 | D — discovery/constants | Has wse account — stock module |
| `ns.stock.hasTixApiAccess` | 0.05 | D — discovery/constants | Has tix api access — stock module |
| `ns.stock.has4SData` | 0.05 | D — discovery/constants | Has4 s data — stock module |
| `ns.stock.has4SDataTixApi` | 0.05 | D — discovery/constants | Has4 s data tix api — stock module |
| `ns.stock.getBonusTime` | 0.00 | D — discovery/constants | Get bonus time — stock module |
| `ns.stock.nextUpdate` | 0.00 | S — market/TIX; verify exact call | Wait for subsystem update; cycle-aware scheduling |
| `ns.stock.getSymbols` | 2.00 | S — market/TIX; verify exact call | Get symbols — stock module |
| `ns.stock.getPrice` | 2.00 | S — market/TIX; verify exact call | Get price — stock module |
| `ns.stock.getOrganization` | 2.00 | S — market/TIX; verify exact call | Get organization — stock module |
| `ns.stock.getAskPrice` | 2.00 | S — market/TIX; verify exact call | Get ask price — stock module |
| `ns.stock.getBidPrice` | 2.00 | S — market/TIX; verify exact call | Get bid price — stock module |
| `ns.stock.getPosition` | 2.00 | S — market/TIX; verify exact call | Get position — stock module |
| `ns.stock.getMaxShares` | 2.00 | S — market/TIX; verify exact call | Get max shares — stock module |
| `ns.stock.getPurchaseCost` | 2.00 | S — market/TIX; verify exact call | Get purchase cost — stock module |
| `ns.stock.getSaleGain` | 2.00 | S — market/TIX; verify exact call | Get sale gain — stock module |
| `ns.stock.buyStock` | 2.50 | S — market/TIX; verify exact call | Buy stock — stock module |
| `ns.stock.sellStock` | 2.50 | S — market/TIX; verify exact call | Sell stock — stock module |
| `ns.stock.buyShort` | 2.50 | S2 — TIX + BN8/SF8.2 | Buy short — stock module |
| `ns.stock.sellShort` | 2.50 | S2 — TIX + BN8/SF8.2 | Sell short — stock module |
| `ns.stock.placeOrder` | 2.50 | S3 — TIX + BN8/SF8.3 | Place order — stock module |
| `ns.stock.cancelOrder` | 2.50 | S3 — TIX + BN8/SF8.3 | Cancel order — stock module |
| `ns.stock.getOrders` | 2.50 | S3 — TIX + BN8/SF8.3 | Get orders — stock module |
| `ns.stock.getVolatility` | 2.50 | S4 — TIX + 4S TIX | Authorized 4S volatility |
| `ns.stock.getForecast` | 2.50 | S4 — TIX + 4S TIX | Authorized 4S probability estimate |
| `ns.stock.purchase4SMarketData` | 2.50 | E — market purchase prerequisites and funds | Purchase4 s market data — stock module |
| `ns.stock.purchase4SMarketDataTixApi` | 2.50 | E — market purchase prerequisites and funds | Purchase4 s market data tix api — stock module |
| `ns.stock.purchaseWseAccount` | 2.50 | E — market purchase prerequisites and funds | Purchase wse account — stock module |
| `ns.stock.purchaseTixApi` | 2.50 | E — market purchase prerequisites and funds | Purchase tix api — stock module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.stock.getConstants`: `getConstants(): StockMarketConstants`
- `ns.stock.hasWseAccount`: `hasWseAccount(): boolean`
- `ns.stock.hasTixApiAccess`: `hasTixApiAccess(): boolean`
- `ns.stock.has4SData`: `has4SData(): boolean`
- `ns.stock.has4SDataTixApi`: `has4SDataTixApi(): boolean`
- `ns.stock.getBonusTime`: `getBonusTime(): number`
- `ns.stock.nextUpdate`: `nextUpdate(): Promise<number>`
- `ns.stock.getSymbols`: `getSymbols(): string[]`
- `ns.stock.getPrice`: `getPrice(sym: string): number`
- `ns.stock.getOrganization`: `getOrganization(sym: string): string`
- `ns.stock.getAskPrice`: `getAskPrice(sym: string): number`
- `ns.stock.getBidPrice`: `getBidPrice(sym: string): number`
- `ns.stock.getPosition`: `getPosition(sym: string): [number, number, number, number]`
- `ns.stock.getMaxShares`: `getMaxShares(sym: string): number`
- `ns.stock.getPurchaseCost`: `getPurchaseCost(sym: string, shares: number, positionType: PositionType): number`
- `ns.stock.getSaleGain`: `getSaleGain(sym: string, shares: number, positionType: PositionType): number`
- `ns.stock.buyStock`: `buyStock(sym: string, shares: number): number`
- `ns.stock.sellStock`: `sellStock(sym: string, shares: number): number`
- `ns.stock.buyShort`: `buyShort(sym: string, shares: number): number`
- `ns.stock.sellShort`: `sellShort(sym: string, shares: number): number`
- `ns.stock.placeOrder`: `placeOrder(sym: string, shares: number, price: number, orderType: OrderType, positionType: PositionType): boolean`
- `ns.stock.cancelOrder`: `cancelOrder(sym: string, shares: number, price: number, orderType: OrderType, positionType: PositionType): void`
- `ns.stock.getOrders`: `getOrders(): Record<string, StockOrder[]>`
- `ns.stock.getVolatility`: `getVolatility(sym: string): number`
- `ns.stock.getForecast`: `getForecast(sym: string): number`
- `ns.stock.purchase4SMarketData`: `purchase4SMarketData(): boolean`
- `ns.stock.purchase4SMarketDataTixApi`: `purchase4SMarketDataTixApi(): boolean`
- `ns.stock.purchaseWseAccount`: `purchaseWseAccount(): boolean`
- `ns.stock.purchaseTixApi`: `purchaseTixApi(): boolean`
