# ns.ui — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.ui.openTail` | 0.00 | O — no general progression gate; context/arguments | Open tail — ui module |
| `ns.ui.renderTail` | 0.00 | O — no general progression gate; context/arguments | Supported script tail UI; investigate status panel |
| `ns.ui.moveTail` | 0.00 | O — no general progression gate; context/arguments | Move tail — ui module |
| `ns.ui.resizeTail` | 0.00 | O — no general progression gate; context/arguments | Resize tail — ui module |
| `ns.ui.closeTail` | 0.00 | O — no general progression gate; context/arguments | Close tail — ui module |
| `ns.ui.setTailTitle` | 0.00 | O — no general progression gate; context/arguments | Set tail title — ui module |
| `ns.ui.setTailFontSize` | 0.00 | O — no general progression gate; context/arguments | Set tail font size — ui module |
| `ns.ui.setTailMinimized` | 0.00 | O — no general progression gate; context/arguments | Set tail minimized — ui module |
| `ns.ui.getTheme` | 0.00 | O — no general progression gate; context/arguments | Get theme — ui module |
| `ns.ui.setTheme` | 0.00 | O — no general progression gate; context/arguments | Set theme — ui module |
| `ns.ui.resetTheme` | 0.00 | O — no general progression gate; context/arguments | Reset theme — ui module |
| `ns.ui.getStyles` | 0.00 | O — no general progression gate; context/arguments | Get styles — ui module |
| `ns.ui.setStyles` | 0.00 | O — no general progression gate; context/arguments | Set styles — ui module |
| `ns.ui.resetStyles` | 0.00 | O — no general progression gate; context/arguments | Reset styles — ui module |
| `ns.ui.getGameInfo` | 0.00 | O — no general progression gate; context/arguments | Version/build/platform detection |
| `ns.ui.clearTerminal` | 0.00 | O — no general progression gate; context/arguments | Clear terminal — ui module |
| `ns.ui.openCodeEditor` | 0.00 | O — no general progression gate; context/arguments | Open code editor — ui module |
| `ns.ui.windowSize` | 0.00 | O — no general progression gate; context/arguments | Window size — ui module |
| `ns.ui.alias` | 0.00 | O — no general progression gate; context/arguments | Alias — ui module |
| `ns.ui.unalias` | 0.00 | O — no general progression gate; context/arguments | Unalias — ui module |
| `ns.ui.getAllAliases` | 0.00 | O — no general progression gate; context/arguments | Get all aliases — ui module |
| `ns.ui.renderPage` | 0.00 | O — no general progression gate; context/arguments | Supported custom game page; not desktop dashboard |
| `ns.ui.createConnectLink` | 5.00 | O — no general progression gate; context/arguments | Create connect link — ui module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.ui.openTail`: `openTail(fn?: FilenameOrPID, host?: string, ...args: ScriptArg[]): void`
- `ns.ui.renderTail`: `renderTail(pid?: number): void`
- `ns.ui.moveTail`: `moveTail(x: number, y: number, pid?: number): void`
- `ns.ui.resizeTail`: `resizeTail(width: number, height: number, pid?: number): void`
- `ns.ui.closeTail`: `closeTail(pid?: number): void`
- `ns.ui.setTailTitle`: `setTailTitle(title: string | ReactNode, pid?: number): void`
- `ns.ui.setTailFontSize`: `setTailFontSize(pixel?: number, fn?: FilenameOrPID, host?: string, ...args: ScriptArg[]): void`
- `ns.ui.setTailMinimized`: `setTailMinimized(minimized: boolean, pid?: number): void`
- `ns.ui.getTheme`: `getTheme(): UserInterfaceTheme`
- `ns.ui.setTheme`: `setTheme(newTheme: UserInterfaceTheme): void`
- `ns.ui.resetTheme`: `resetTheme(): void`
- `ns.ui.getStyles`: `getStyles(): IStyleSettings`
- `ns.ui.setStyles`: `setStyles(newStyles: IStyleSettings): void`
- `ns.ui.resetStyles`: `resetStyles(): void`
- `ns.ui.getGameInfo`: `getGameInfo(): GameInfo`
- `ns.ui.clearTerminal`: `clearTerminal(): void`
- `ns.ui.openCodeEditor`: `openCodeEditor(files?: string | string[], editorOptions?: EditorOptions): void`
- `ns.ui.windowSize`: `windowSize(): [number, number]`
- `ns.ui.alias`: `alias(alias: string, substitution: string, isGlobal?: boolean): void`
- `ns.ui.unalias`: `unalias(alias: string): boolean`
- `ns.ui.getAllAliases`: `getAllAliases(): Map<string, { substitution: string; isGlobal: boolean }>`
- `ns.ui.renderPage`: `renderPage(node: ReactNode): void`
- `ns.ui.createConnectLink`: `createConnectLink(connectPath: string[], linkText?: string): ReactElement`
