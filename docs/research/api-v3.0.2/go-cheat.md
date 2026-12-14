# ns.go.cheat — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.go.cheat.getCheatSuccessChance` | 1.00 | P14 — SF14.2 or BN14 second run | Get cheat success chance — go module |
| `ns.go.cheat.getCheatCount` | 1.00 | P14 — SF14.2 or BN14 second run | Get cheat count — go module |
| `ns.go.cheat.removeRouter` | 8.00 | P14 — SF14.2 or BN14 second run | Remove router — go module |
| `ns.go.cheat.playTwoMoves` | 8.00 | P14 — SF14.2 or BN14 second run | Play two moves — go module |
| `ns.go.cheat.repairOfflineNode` | 8.00 | P14 — SF14.2 or BN14 second run | Repair offline node — go module |
| `ns.go.cheat.destroyNode` | 8.00 | P14 — SF14.2 or BN14 second run | Destroy node — go module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.go.cheat.getCheatSuccessChance`: `getCheatSuccessChance(cheatCount?: number, playAsWhite?: boolean): number`
- `ns.go.cheat.getCheatCount`: `getCheatCount(playAsWhite?: boolean): number`
- `ns.go.cheat.removeRouter`: `removeRouter( x: number, y: number, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.cheat.playTwoMoves`: `playTwoMoves( x1: number, y1: number, x2: number, y2: number, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.cheat.repairOfflineNode`: `repairOfflineNode( x: number, y: number, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.cheat.destroyNode`: `destroyNode( x: number, y: number, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
