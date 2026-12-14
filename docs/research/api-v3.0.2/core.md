# Core ns — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.sprintf` | 0.00 | O — no general progression gate identified; validate state | Sprintf — runtime |
| `ns.vsprintf` | 0.00 | O — no general progression gate identified; validate state | Vsprintf — runtime |
| `ns.scan` | 0.20 | O — no general progression gate identified; validate state | Discover adjacent game servers; topology |
| `ns.hack` | 0.10 | E — valid target/root; hacking level for hack | Extract in-game money; timed worker |
| `ns.hackAnalyzeThreads` | 1.00 | O — no general progression gate identified; validate state | Hack analyze threads — runtime |
| `ns.hackAnalyze` | 1.00 | O — no general progression gate identified; validate state | Hack analyze — runtime |
| `ns.hackAnalyzeSecurity` | 1.00 | O — no general progression gate identified; validate state | Hack analyze security — runtime |
| `ns.hackAnalyzeChance` | 1.00 | O — no general progression gate identified; validate state | Hack analyze chance — runtime |
| `ns.sleep` | 0.00 | O — no general progression gate identified; validate state | Sleep — runtime |
| `ns.asleep` | 0.00 | O — no general progression gate identified; validate state | Asleep — runtime |
| `ns.share` | 2.40 | O — no general progression gate identified; validate state | Share — runtime |
| `ns.getSharePower` | 0.20 | O — no general progression gate identified; validate state | Get share power — runtime |
| `ns.grow` | 0.15 | E — valid target/root; hacking level for hack | Restore target money; growth worker |
| `ns.growthAnalyze` | 1.00 | O — no general progression gate identified; validate state | Growth analyze — runtime |
| `ns.growthAnalyzeSecurity` | 1.00 | O — no general progression gate identified; validate state | Growth analyze security — runtime |
| `ns.weaken` | 0.15 | E — valid target/root; hacking level for hack | Reduce security; preparation and batch worker |
| `ns.weakenAnalyze` | 1.00 | O — no general progression gate identified; validate state | Weaken analyze — runtime |
| `ns.print` | 0.00 | O — no general progression gate identified; validate state | Print — runtime |
| `ns.printf` | 0.00 | O — no general progression gate identified; validate state | Printf — runtime |
| `ns.tprint` | 0.00 | O — no general progression gate identified; validate state | Tprint — runtime |
| `ns.tprintf` | 0.00 | O — no general progression gate identified; validate state | Tprintf — runtime |
| `ns.clearLog` | 0.00 | O — no general progression gate identified; validate state | Clear log — runtime |
| `ns.disableLog` | 0.00 | O — no general progression gate identified; validate state | Disable log — runtime |
| `ns.enableLog` | 0.00 | O — no general progression gate identified; validate state | Enable log — runtime |
| `ns.isLogEnabled` | 0.00 | O — no general progression gate identified; validate state | Is log enabled — runtime |
| `ns.getScriptLogs` | 0.00 | O — no general progression gate identified; validate state | Get script logs — runtime |
| `ns.hasTorRouter` | 0.05 | O — no general progression gate identified; validate state | Has tor router — runtime |
| `ns.nuke` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Nuke — runtime |
| `ns.brutessh` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Brutessh — runtime |
| `ns.ftpcrack` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Ftpcrack — runtime |
| `ns.relaysmtp` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Relaysmtp — runtime |
| `ns.httpworm` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Httpworm — runtime |
| `ns.sqlinject` | 0.05 | E — corresponding .exe; NUKE needs enough open ports | Sqlinject — runtime |
| `ns.run` | 1.00 | E — host/file/RAM/ownership as applicable | Local agent dispatch |
| `ns.exec` | 1.30 | E — host/file/RAM/ownership as applicable | Distributed worker dispatch |
| `ns.spawn` | 2.00 | E — host/file/RAM/ownership as applicable | Replace current script with later launch |
| `ns.self` | 0.00 | O — no general progression gate identified; validate state | Self — runtime |
| `ns.kill` | 0.50 | E — host/file/RAM/ownership as applicable | Kill — runtime |
| `ns.killall` | 0.50 | E — host/file/RAM/ownership as applicable | Killall — runtime |
| `ns.exit` | 0.00 | O — no general progression gate identified; validate state | Exit — runtime |
| `ns.atExit` | 0.00 | O — no general progression gate identified; validate state | At exit — runtime |
| `ns.scp` | 0.60 | E — host/file/RAM/ownership as applicable | Deploy files to execution hosts |
| `ns.ls` | 0.20 | O — no general progression gate identified; validate state | Ls — runtime |
| `ns.ps` | 0.20 | O — no general progression gate identified; validate state | List processes; reconcile managed and unrelated workloads |
| `ns.getRecentScripts` | 0.20 | O — no general progression gate identified; validate state | Get recent scripts — runtime |
| `ns.hasRootAccess` | 0.05 | O — no general progression gate identified; validate state | Has root access — runtime |
| `ns.getHostname` | 0.05 | O — no general progression gate identified; validate state | Get hostname — runtime |
| `ns.getIP` | 0.05 | O — no general progression gate identified; validate state | Get ip — runtime |
| `ns.getHackingLevel` | 0.05 | O — no general progression gate identified; validate state | Get hacking level — runtime |
| `ns.getHackingMultipliers` | 0.25 | O — no general progression gate identified; validate state | Get hacking multipliers — runtime |
| `ns.getHacknetMultipliers` | 0.25 | O — no general progression gate identified; validate state | Get hacknet multipliers — runtime |
| `ns.getBitNodeMultipliers` | 4.00 | P5 — BN5 or active SF5 | Read BitNode modifiers for strategy models |
| `ns.getServer` | 2.00 | O — no general progression gate identified; validate state | Full server snapshot; compare cost with individual fields |
| `ns.getServerMoneyAvailable` | 0.10 | O — no general progression gate identified; validate state | Get server money available — runtime |
| `ns.getServerSecurityLevel` | 0.10 | O — no general progression gate identified; validate state | Get server security level — runtime |
| `ns.getServerBaseSecurityLevel` | 0.10 | O — no general progression gate identified; validate state | Get server base security level — runtime |
| `ns.getServerMinSecurityLevel` | 0.10 | O — no general progression gate identified; validate state | Get server min security level — runtime |
| `ns.getServerRequiredHackingLevel` | 0.10 | O — no general progression gate identified; validate state | Get server required hacking level — runtime |
| `ns.getServerMaxMoney` | 0.10 | O — no general progression gate identified; validate state | Get server max money — runtime |
| `ns.getServerGrowth` | 0.10 | O — no general progression gate identified; validate state | Get server growth — runtime |
| `ns.getServerNumPortsRequired` | 0.10 | O — no general progression gate identified; validate state | Get server num ports required — runtime |
| `ns.getServerMaxRam` | 0.05 | O — no general progression gate identified; validate state | Get server max ram — runtime |
| `ns.getServerUsedRam` | 0.05 | O — no general progression gate identified; validate state | Get server used ram — runtime |
| `ns.dnsLookup` | 0.05 | O — no general progression gate identified; validate state | Dns lookup — runtime |
| `ns.serverExists` | 0.10 | O — no general progression gate identified; validate state | Server exists — runtime |
| `ns.fileExists` | 0.10 | O — no general progression gate identified; validate state | File exists — runtime |
| `ns.isRunning` | 0.10 | O — no general progression gate identified; validate state | Is running — runtime |
| `ns.write` | 0.00 | E — host/file/RAM/ownership as applicable | Write — runtime |
| `ns.tryWritePort` | 0.00 | O — no general progression gate identified; validate state | Try write port — runtime |
| `ns.read` | 0.00 | O — no general progression gate identified; validate state | Read — runtime |
| `ns.getFileMetadata` | 0.00 | O — no general progression gate identified; validate state | Get file metadata — runtime |
| `ns.peek` | 0.00 | O — no general progression gate identified; validate state | Peek — runtime |
| `ns.clear` | 0.00 | O — no general progression gate identified; validate state | Clear — runtime |
| `ns.writePort` | 0.00 | O — no general progression gate identified; validate state | Write port — runtime |
| `ns.nextPortWrite` | 0.00 | O — no general progression gate identified; validate state | Next port write — runtime |
| `ns.readPort` | 0.00 | O — no general progression gate identified; validate state | Read port — runtime |
| `ns.getPortHandle` | 0.00 | O — no general progression gate identified; validate state | Get port handle — runtime |
| `ns.rm` | 0.60 | E — host/file/RAM/ownership as applicable | Rm — runtime |
| `ns.scriptRunning` | 1.00 | O — no general progression gate identified; validate state | Script running — runtime |
| `ns.scriptKill` | 1.00 | E — host/file/RAM/ownership as applicable | Script kill — runtime |
| `ns.getScriptName` | 0.00 | O — no general progression gate identified; validate state | Get script name — runtime |
| `ns.getScriptRam` | 0.10 | O — no general progression gate identified; validate state | Measure script allocation before scheduling |
| `ns.getHackTime` | 0.05 | O — no general progression gate identified; validate state | Get hack time — runtime |
| `ns.getGrowTime` | 0.05 | O — no general progression gate identified; validate state | Get grow time — runtime |
| `ns.getWeakenTime` | 0.05 | O — no general progression gate identified; validate state | Get weaken time — runtime |
| `ns.getTotalScriptIncome` | 0.10 | O — no general progression gate identified; validate state | Get total script income — runtime |
| `ns.getScriptIncome` | 0.10 | O — no general progression gate identified; validate state | Get script income — runtime |
| `ns.getTotalScriptExpGain` | 0.10 | O — no general progression gate identified; validate state | Get total script exp gain — runtime |
| `ns.getScriptExpGain` | 0.10 | O — no general progression gate identified; validate state | Get script exp gain — runtime |
| `ns.getRunningScript` | 0.30 | O — no general progression gate identified; validate state | Get running script — runtime |
| `ns.ramOverride` | 0.00 | X — excluded from normal automation | Ram override — runtime |
| `ns.prompt` | 0.00 | O — no general progression gate identified; validate state | Prompt — runtime |
| `ns.wget` | 0.00 | O — no general progression gate identified; validate state | Wget — runtime |
| `ns.getFavorToDonate` | 0.10 | O — no general progression gate identified; validate state | Get favor to donate — runtime |
| `ns.getPlayer` | 0.50 | O — no general progression gate identified; validate state | Player snapshot for dashboard and strategy |
| `ns.getMoneySources` | 1.00 | O — no general progression gate identified; validate state | Income accounting for economy dashboard |
| `ns.mv` | 0.00 | E — host/file/RAM/ownership as applicable | Mv — runtime |
| `ns.getResetInfo` | 1.00 | O — no general progression gate identified; validate state | Progression epoch and reset detection |
| `ns.getFunctionRamCost` | 0.00 | O — no general progression gate identified; validate state | Measure current API cost |
| `ns.toast` | 0.00 | O — no general progression gate identified; validate state | Toast — runtime |
| `ns.clearPort` | 0.00 | O — no general progression gate identified; validate state | Clear port — runtime |
| `ns.openDevMenu` | 0.00 | X — excluded from normal automation | Open dev menu — runtime |
| `ns.alert` | 0.00 | O — no general progression gate identified; validate state | Alert — runtime |
| `ns.flags` | 0.00 | O — no general progression gate identified; validate state | Flags — runtime |
| `ns.exploit` | 0.00 | X — excluded from normal automation | Exploit — runtime |
| `ns.bypass` | 0.00 | X — excluded from normal automation | Bypass — runtime |
| `ns.alterReality` | 0.00 | X — excluded from normal automation | Alter reality — runtime |
| `ns.rainbow` | 0.00 | X — excluded from normal automation | Rainbow — runtime |
| `ns.tprintRaw` | 0.00 | O — no general progression gate identified; validate state | Tprint raw — runtime |
| `ns.printRaw` | 0.00 | O — no general progression gate identified; validate state | Print raw — runtime |
| `ns.dynamicImport` | 0.00 | X — excluded from normal automation | Dynamic import — runtime |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.sprintf`: `sprintf(format: string, ...args: any[]): string`
- `ns.vsprintf`: `vsprintf(format: string, args: any[]): string`
- `ns.scan`: `scan(host?: string | null, returnOpts?: HostReturnOptions): string[]`
- `ns.hack`: `hack(host?: string, opts?: BasicHGWOptions): Promise<number>`
- `ns.hackAnalyzeThreads`: `hackAnalyzeThreads(host: string, hackAmount: number): number`
- `ns.hackAnalyze`: `hackAnalyze(host: string): number`
- `ns.hackAnalyzeSecurity`: `hackAnalyzeSecurity(threads: number, host?: string): number`
- `ns.hackAnalyzeChance`: `hackAnalyzeChance(host?: string): number`
- `ns.sleep`: `sleep(millis?: number): Promise<true>`
- `ns.asleep`: `asleep(millis?: number): Promise<true>`
- `ns.share`: `share(): Promise<void>`
- `ns.getSharePower`: `getSharePower(): number`
- `ns.grow`: `grow(host?: string, opts?: BasicHGWOptions): Promise<number>`
- `ns.growthAnalyze`: `growthAnalyze(host: string, multiplier: number, cores?: number): number`
- `ns.growthAnalyzeSecurity`: `growthAnalyzeSecurity(threads: number, host?: string, cores?: number): number`
- `ns.weaken`: `weaken(host?: string, opts?: BasicHGWOptions): Promise<number>`
- `ns.weakenAnalyze`: `weakenAnalyze(threads: number, cores?: number): number`
- `ns.print`: `print(...args: any[]): void`
- `ns.printf`: `printf(format: string, ...args: any[]): void`
- `ns.tprint`: `tprint(...args: any[]): void`
- `ns.tprintf`: `tprintf(format: string, ...values: any[]): void`
- `ns.clearLog`: `clearLog(): void`
- `ns.disableLog`: `disableLog(fn: string): void`
- `ns.enableLog`: `enableLog(fn: string): void`
- `ns.isLogEnabled`: `isLogEnabled(fn: string): boolean`
- `ns.getScriptLogs`: `getScriptLogs(fn?: FilenameOrPID, host?: string, ...args: ScriptArg[]): string[]`
- `ns.hasTorRouter`: `hasTorRouter(): boolean`
- `ns.nuke`: `nuke(host?: string): boolean`
- `ns.brutessh`: `brutessh(host?: string): boolean`
- `ns.ftpcrack`: `ftpcrack(host?: string): boolean`
- `ns.relaysmtp`: `relaysmtp(host?: string): boolean`
- `ns.httpworm`: `httpworm(host?: string): boolean`
- `ns.sqlinject`: `sqlinject(host?: string): boolean`
- `ns.run`: `run(script: string, threadOrOptions?: number | RunOptions, ...args: ScriptArg[]): number`
- `ns.exec`: `exec(script: string, host: string, threadOrOptions?: number | RunOptions, ...args: ScriptArg[]): number`
- `ns.spawn`: `spawn(script: string, threadOrOptions?: number | SpawnOptions, ...args: ScriptArg[]): never`
- `ns.self`: `self(): RunningScript`
- `ns.kill`: `kill(pid: number): boolean`
- `ns.killall`: `killall(host?: string, safetyGuard?: boolean): boolean`
- `ns.exit`: `exit(): never`
- `ns.atExit`: `atExit(f: () => void, id?: string): void`
- `ns.scp`: `scp(files: string | string[], destination: string, source?: string): boolean`
- `ns.ls`: `ls(host?: string, substring?: string): string[]`
- `ns.ps`: `ps(host?: string): ProcessInfo[]`
- `ns.getRecentScripts`: `getRecentScripts(): RecentScript[]`
- `ns.hasRootAccess`: `hasRootAccess(host?: string): boolean`
- `ns.getHostname`: `getHostname(): string`
- `ns.getIP`: `getIP(): string`
- `ns.getHackingLevel`: `getHackingLevel(): number`
- `ns.getHackingMultipliers`: `getHackingMultipliers(): HackingMultipliers`
- `ns.getHacknetMultipliers`: `getHacknetMultipliers(): HacknetMultipliers`
- `ns.getBitNodeMultipliers`: `getBitNodeMultipliers(n?: number, lvl?: number): BitNodeMultipliers`
- `ns.getServer`: `getServer(host?: string): Server & { isOnline?: boolean }`
- `ns.getServerMoneyAvailable`: `getServerMoneyAvailable(host?: string): number`
- `ns.getServerSecurityLevel`: `getServerSecurityLevel(host?: string): number`
- `ns.getServerBaseSecurityLevel`: `getServerBaseSecurityLevel(host?: string): number`
- `ns.getServerMinSecurityLevel`: `getServerMinSecurityLevel(host?: string): number`
- `ns.getServerRequiredHackingLevel`: `getServerRequiredHackingLevel(host?: string): number`
- `ns.getServerMaxMoney`: `getServerMaxMoney(host?: string): number`
- `ns.getServerGrowth`: `getServerGrowth(host?: string): number`
- `ns.getServerNumPortsRequired`: `getServerNumPortsRequired(host?: string): number`
- `ns.getServerMaxRam`: `getServerMaxRam(host?: string): number`
- `ns.getServerUsedRam`: `getServerUsedRam(host?: string): number`
- `ns.dnsLookup`: `dnsLookup(host?: string): string`
- `ns.serverExists`: `serverExists(host?: string): boolean`
- `ns.fileExists`: `fileExists(filename: string, host?: string): boolean`
- `ns.isRunning`: `isRunning(script?: FilenameOrPID, host?: string, ...args: ScriptArg[]): boolean`
- `ns.write`: `write(filename: string, data?: string, mode?: "w" | "a"): void`
- `ns.tryWritePort`: `tryWritePort(portNumber: number, data: any): boolean`
- `ns.read`: `read(filename: string): string`
- `ns.getFileMetadata`: `getFileMetadata(filename: string, host?: string): FileMetadata | null`
- `ns.peek`: `peek(portNumber: number): any`
- `ns.clear`: `clear(handle: string): void`
- `ns.writePort`: `writePort(portNumber: number, data: any): any`
- `ns.nextPortWrite`: `nextPortWrite(port: number): Promise<void>`
- `ns.readPort`: `readPort(portNumber: number): any`
- `ns.getPortHandle`: `getPortHandle(portNumber: number): NetscriptPort`
- `ns.rm`: `rm(name: string, host?: string): boolean`
- `ns.scriptRunning`: `scriptRunning(script: string, host?: string): boolean`
- `ns.scriptKill`: `scriptKill(script: string, host?: string): boolean`
- `ns.getScriptName`: `getScriptName(): string`
- `ns.getScriptRam`: `getScriptRam(script: string, host?: string): number`
- `ns.getHackTime`: `getHackTime(host?: string): number`
- `ns.getGrowTime`: `getGrowTime(host?: string): number`
- `ns.getWeakenTime`: `getWeakenTime(host?: string): number`
- `ns.getTotalScriptIncome`: `getTotalScriptIncome(): [number, number]`
- `ns.getScriptIncome`: `getScriptIncome(script: string, host?: string, ...args: ScriptArg[]): number`
- `ns.getTotalScriptExpGain`: `getTotalScriptExpGain(): number`
- `ns.getScriptExpGain`: `getScriptExpGain(script: string, host?: string, ...args: ScriptArg[]): number`
- `ns.getRunningScript`: `getRunningScript(filename?: FilenameOrPID, host?: string, ...args: ScriptArg[]): RunningScript | null`
- `ns.ramOverride`: `ramOverride(ram?: number): number`
- `ns.prompt`: `prompt( txt: string, options?: { type?: "boolean" | "text" | "select"; choices?: (string | number)[] }, ): Promise<boolean | string>`
- `ns.wget`: `wget(url: string, target: string, host?: string): Promise<boolean>`
- `ns.getFavorToDonate`: `getFavorToDonate(): number`
- `ns.getPlayer`: `getPlayer(): Player`
- `ns.getMoneySources`: `getMoneySources(): MoneySources`
- `ns.mv`: `mv(host: string, source: string, destination: string): void`
- `ns.getResetInfo`: `getResetInfo(): ResetInfo`
- `ns.getFunctionRamCost`: `getFunctionRamCost(name: string): number`
- `ns.toast`: `toast(msg: string, variant?: ToastVariant, duration?: number | null): void`
- `ns.clearPort`: `clearPort(portNumber: number): void`
- `ns.openDevMenu`: No matching declaration extracted; verify before use.
- `ns.alert`: `alert(...args: any[]): void`
- `ns.flags`: `flags(schema: [string, any][]): { [key: string]: any`
- `ns.exploit`: No matching declaration extracted; verify before use.
- `ns.bypass`: No matching declaration extracted; verify before use.
- `ns.alterReality`: No matching declaration extracted; verify before use.
- `ns.rainbow`: No matching declaration extracted; verify before use.
- `ns.tprintRaw`: `tprintRaw(node: ReactNode): void`
- `ns.printRaw`: `printRaw(node: ReactNode): void`
- `ns.dynamicImport`: `dynamicImport(path: string): Promise<any>`
