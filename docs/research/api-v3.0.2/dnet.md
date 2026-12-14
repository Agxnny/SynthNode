# ns.dnet — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.dnet.authenticate` | 0.40 | DN — Darkscape and server/session/program requirements; exceptions possible | Authenticate — dnet module |
| `ns.dnet.connectToSession` | 0.05 | DN — Darkscape and server/session/program requirements; exceptions possible | Connect to session — dnet module |
| `ns.dnet.freezeServer` | 2.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Freeze server — dnet module |
| `ns.dnet.heartbleed` | 0.60 | DN — Darkscape and server/session/program requirements; exceptions possible | Heartbleed — dnet module |
| `ns.dnet.openCache` | 2.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Open cache — dnet module |
| `ns.dnet.probe` | 0.20 | DN — Darkscape and server/session/program requirements; exceptions possible | Probe — dnet module |
| `ns.dnet.setStasisLink` | 12.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Set stasis link — dnet module |
| `ns.dnet.getStasisLinkLimit` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Get stasis link limit — dnet module |
| `ns.dnet.getStasisLinkedServers` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Get stasis linked servers — dnet module |
| `ns.dnet.getServer` | 2.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Full server snapshot; compare cost with individual fields |
| `ns.dnet.getServerDetails` | 0.10 | DN — Darkscape and server/session/program requirements; exceptions possible | Get server details — dnet module |
| `ns.dnet.induceServerMigration` | 4.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Induce server migration — dnet module |
| `ns.dnet.unleashStormSeed` | 0.10 | DN — Darkscape and server/session/program requirements; exceptions possible | Unleash storm seed — dnet module |
| `ns.dnet.isDarknetServer` | 0.10 | DN — Darkscape and server/session/program requirements; exceptions possible | Is darknet server — dnet module |
| `ns.dnet.memoryReallocation` | 1.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Memory reallocation — dnet module |
| `ns.dnet.getBlockedRam` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Get blocked ram — dnet module |
| `ns.dnet.getDepth` | 0.10 | DN — Darkscape and server/session/program requirements; exceptions possible | Get depth — dnet module |
| `ns.dnet.promoteStock` | 2.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Promote stock — dnet module |
| `ns.dnet.phishingAttack` | 2.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Phishing attack — dnet module |
| `ns.dnet.getDarknetInstability` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Get darknet instability — dnet module |
| `ns.dnet.nextMutation` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Next mutation — dnet module |
| `ns.dnet.getServerRequiredCharismaLevel` | 0.10 | DN — Darkscape and server/session/program requirements; exceptions possible | Get server required charisma level — dnet module |
| `ns.dnet.labreport` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Labreport — dnet module |
| `ns.dnet.labradar` | 0.00 | DN — Darkscape and server/session/program requirements; exceptions possible | Labradar — dnet module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.dnet.authenticate`: `authenticate(host: string, password: string, additionalMsec?: number): Promise<DarknetResult & { data?: any }>`
- `ns.dnet.connectToSession`: `connectToSession(host: string, password: string): DarknetResult`
- `ns.dnet.freezeServer`: `freezeServer(host: string): DarknetResult`
- `ns.dnet.heartbleed`: `heartbleed(host: string, options?: HeartbleedOptions): Promise<DarknetResult & { logs: string[] }>`
- `ns.dnet.openCache`: `openCache(filename: string, suppressToast?: boolean): CacheResult`
- `ns.dnet.probe`: `probe(returnByIP?: boolean): string[]`
- `ns.dnet.setStasisLink`: `setStasisLink(shouldLink?: boolean): Promise<DarknetResult>`
- `ns.dnet.getStasisLinkLimit`: `getStasisLinkLimit(): number`
- `ns.dnet.getStasisLinkedServers`: `getStasisLinkedServers(returnByIP?: boolean): string[]`
- `ns.dnet.getServer`: No matching declaration extracted; verify before use.
- `ns.dnet.getServerDetails`: `getServerDetails(host?: string): DarknetServerDetails & { isOnline: boolean }`
- `ns.dnet.induceServerMigration`: `induceServerMigration(host: string): Promise<DarknetResult & { progress: number }>`
- `ns.dnet.unleashStormSeed`: `unleashStormSeed(): DarknetResult`
- `ns.dnet.isDarknetServer`: `isDarknetServer(host?: string): boolean`
- `ns.dnet.memoryReallocation`: `memoryReallocation(host?: string): Promise<DarknetResult>`
- `ns.dnet.getBlockedRam`: `getBlockedRam(host?: string): number`
- `ns.dnet.getDepth`: `getDepth(host?: string): number`
- `ns.dnet.promoteStock`: `promoteStock(sym: string): Promise<DarknetResult>`
- `ns.dnet.phishingAttack`: `phishingAttack(): Promise<DarknetResult>`
- `ns.dnet.getDarknetInstability`: `getDarknetInstability(): DarknetInstability`
- `ns.dnet.nextMutation`: `nextMutation(): Promise<void>`
- `ns.dnet.getServerRequiredCharismaLevel`: `getServerRequiredCharismaLevel(host: string): number`
- `ns.dnet.labreport`: `labreport(): Promise<Result<any>>`
- `ns.dnet.labradar`: `labradar(): Promise<Result<any>>`
