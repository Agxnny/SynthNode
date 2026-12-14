# ns.go.analysis — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.go.analysis.getValidMoves` | 8.00 | E — active board/turn/move rules | Legal-move mask |
| `ns.go.analysis.getChains` | 16.00 | E — active board/turn/move rules | Get chains — go module |
| `ns.go.analysis.getLiberties` | 16.00 | E — active board/turn/move rules | Get liberties — go module |
| `ns.go.analysis.getControlledEmptyNodes` | 16.00 | E — active board/turn/move rules | Get controlled empty nodes — go module |
| `ns.go.analysis.getStats` | 0.00 | E — active board/turn/move rules | Get stats — go module |
| `ns.go.analysis.resetStats` | 0.00 | E — active board/turn/move rules | Reset stats — go module |
| `ns.go.analysis.setTestingBoardState` | 4.00 | E — active board/turn/move rules | Set testing board state — go module |
| `ns.go.analysis.highlightPoint` | 0.00 | E — active board/turn/move rules | Highlight point — go module |
| `ns.go.analysis.clearPointHighlight` | 0.00 | E — active board/turn/move rules | Clear point highlight — go module |
| `ns.go.analysis.clearAllPointHighlights` | 0.00 | E — active board/turn/move rules | Clear all point highlights — go module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.go.analysis.getValidMoves`: `getValidMoves(boardState?: string[] | boolean, priorBoardState?: string[], playAsWhite?: boolean): boolean[][]`
- `ns.go.analysis.getChains`: `getChains(boardState?: string[]): (number | null)[][]`
- `ns.go.analysis.getLiberties`: `getLiberties(boardState?: string[]): number[][]`
- `ns.go.analysis.getControlledEmptyNodes`: `getControlledEmptyNodes(boardState?: string[]): string[]`
- `ns.go.analysis.getStats`: `getStats(): Partial<Record<GoOpponent, SimpleOpponentStats>>`
- `ns.go.analysis.resetStats`: `resetStats(resetAll?: boolean): void`
- `ns.go.analysis.setTestingBoardState`: `setTestingBoardState(boardState: string[], komi?: number, nextPlayerIsWhite?: boolean): void`
- `ns.go.analysis.highlightPoint`: `highlightPoint(x: number, y: number, color?: string, text?: string): void`
- `ns.go.analysis.clearPointHighlight`: `clearPointHighlight(x: number, y: number): void`
- `ns.go.analysis.clearAllPointHighlights`: `clearAllPointHighlights(): void`
