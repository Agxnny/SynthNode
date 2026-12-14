# ns.port — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.port.getHandle` | 0.00 | O — no general progression gate; context/arguments | Get handle — port module |
| `ns.port.isEmpty` | 0.00 | O — no general progression gate; context/arguments | Is empty — port module |
| `ns.port.isFull` | 0.00 | O — no general progression gate; context/arguments | Is full — port module |
| `ns.port.peek` | 0.00 | O — no general progression gate; context/arguments | Peek — port module |
| `ns.port.read` | 0.00 | O — no general progression gate; context/arguments | Read — port module |
| `ns.port.write` | 0.00 | O — no general progression gate; context/arguments | Write — port module |
| `ns.port.tryWrite` | 0.00 | O — no general progression gate; context/arguments | Try write — port module |
| `ns.port.nextWrite` | 0.00 | O — no general progression gate; context/arguments | Next write — port module |
| `ns.port.clear` | 0.00 | O — no general progression gate; context/arguments | Clear — port module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.port.getHandle`: `getHandle(portNumber: number): NetscriptPort`
- `ns.port.isEmpty`: `isEmpty(portNumber: number): boolean`
- `ns.port.isFull`: `isFull(portNumber: number): boolean`
- `ns.port.peek`: `peek(portNumber: number): any`
- `ns.port.read`: `read(portNumber: number): any`
- `ns.port.write`: `write(portNumber: number, data: any): any`
- `ns.port.tryWrite`: `tryWrite(portNumber: number, data: any): boolean`
- `ns.port.nextWrite`: `nextWrite(port: number): Promise<void>`
- `ns.port.clear`: `clear(portNumber: number): void`
