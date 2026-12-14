# ns.format — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.format.number` | 0.00 | O — no general progression gate; context/arguments | Number — format module |
| `ns.format.ram` | 0.00 | O — no general progression gate; context/arguments | Ram — format module |
| `ns.format.percent` | 0.00 | O — no general progression gate; context/arguments | Percent — format module |
| `ns.format.time` | 0.00 | O — no general progression gate; context/arguments | Time — format module |
| `ns.format.money` | 0.00 | O — no general progression gate; context/arguments | Money — format module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.format.number`: `number(n: number, fractionalDigits?: number, suffixStart?: number, isInteger?: boolean): string`
- `ns.format.ram`: `ram(n: number, fractionalDigits?: number): string`
- `ns.format.percent`: `percent(n: number, fractionalDigits?: number, suffixStart?: number): string`
- `ns.format.time`: `time(milliseconds: number, milliPrecision?: boolean): string`
- `ns.format.money`: `money(n: number, exponential?: boolean): string`
