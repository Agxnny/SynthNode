# ns.codingcontract — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.codingcontract.attempt` | 10.00 | E — existing contract/host/tries; dummy/catalog exceptions | Submit contract solution; conserve tries |
| `ns.codingcontract.getContractType` | 5.00 | E — existing contract/host/tries; dummy/catalog exceptions | Get contract type — codingcontract module |
| `ns.codingcontract.getData` | 5.00 | E — existing contract/host/tries; dummy/catalog exceptions | Get data — codingcontract module |
| `ns.codingcontract.getContract` | 15.00 | E — existing contract/host/tries; dummy/catalog exceptions | Read contract bundle |
| `ns.codingcontract.getDescription` | 5.00 | E — existing contract/host/tries; dummy/catalog exceptions | Get description — codingcontract module |
| `ns.codingcontract.getNumTriesRemaining` | 2.00 | E — existing contract/host/tries; dummy/catalog exceptions | Get num tries remaining — codingcontract module |
| `ns.codingcontract.createDummyContract` | 2.00 | E — existing contract/host/tries; dummy/catalog exceptions | Create dummy contract — codingcontract module |
| `ns.codingcontract.getContractTypes` | 0.00 | E — existing contract/host/tries; dummy/catalog exceptions | Get contract types — codingcontract module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.codingcontract.attempt`: `attempt(answer: any, filename: string, host?: string): string`
- `ns.codingcontract.getContractType`: `getContractType(filename: string, host?: string): CodingContractName`
- `ns.codingcontract.getData`: `getData(filename: string, host?: string): any`
- `ns.codingcontract.getContract`: `getContract(filename: string, host?: string): CodingContractObject`
- `ns.codingcontract.getDescription`: `getDescription(filename: string, host?: string): string`
- `ns.codingcontract.getNumTriesRemaining`: `getNumTriesRemaining(filename: string, host?: string): number`
- `ns.codingcontract.createDummyContract`: `createDummyContract(type: CodingContractName, host?: string): string | null`
- `ns.codingcontract.getContractTypes`: `getContractTypes(): CodingContractName[]`
