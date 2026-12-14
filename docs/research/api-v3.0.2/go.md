# ns.go — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.go.makeMove` | 4.00 | E — active board/turn/move rules | Apply chosen in-game move |
| `ns.go.passTurn` | 0.00 | E — active board/turn/move rules | Pass turn — go module |
| `ns.go.getBoardState` | 4.00 | E — active board/turn/move rules | Read IPvGO board for external solver |
| `ns.go.getMoveHistory` | 0.00 | E — active board/turn/move rules | Get move history — go module |
| `ns.go.getCurrentPlayer` | 0.00 | E — active board/turn/move rules | Get current player — go module |
| `ns.go.getGameState` | 0.00 | E — active board/turn/move rules | Get game state — go module |
| `ns.go.getOpponent` | 0.00 | E — active board/turn/move rules | Get opponent — go module |
| `ns.go.opponentNextTurn` | 0.00 | E — active board/turn/move rules | Opponent next turn — go module |
| `ns.go.resetBoardState` | 0.00 | E — active board/turn/move rules | Reset board state — go module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.go.makeMove`: `makeMove( x: number, y: number, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.passTurn`: `passTurn(passAsWhite?: boolean): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.getBoardState`: `getBoardState(): string[]`
- `ns.go.getMoveHistory`: `getMoveHistory(): string[][]`
- `ns.go.getCurrentPlayer`: `getCurrentPlayer(): "White" | "Black" | "None"`
- `ns.go.getGameState`: `getGameState(): { currentPlayer: "White" | "Black" | "None"`
- `ns.go.getOpponent`: `getOpponent(): GoOpponent`
- `ns.go.opponentNextTurn`: `opponentNextTurn( logOpponentMove?: boolean, playAsWhite?: boolean, ): Promise<{ type: "move" | "pass" | "gameOver"`
- `ns.go.resetBoardState`: `resetBoardState(opponent: GoOpponent, boardSize: 5 | 7 | 9 | 13): string[] | undefined`
