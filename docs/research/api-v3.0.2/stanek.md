# ns.stanek — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.stanek.giftWidth` | 0.40 | A — Stanek Gift augmentation; fragment requirements | Gift width — stanek module |
| `ns.stanek.giftHeight` | 0.40 | A — Stanek Gift augmentation; fragment requirements | Gift height — stanek module |
| `ns.stanek.chargeFragment` | 0.40 | A — Stanek Gift augmentation; fragment requirements | Charge fragment — stanek module |
| `ns.stanek.fragmentDefinitions` | 0.00 | A — Stanek Gift augmentation; fragment requirements | Fragment definitions — stanek module |
| `ns.stanek.activeFragments` | 5.00 | A — Stanek Gift augmentation; fragment requirements | Active fragments — stanek module |
| `ns.stanek.clearGift` | 0.00 | A — Stanek Gift augmentation; fragment requirements | Clear gift — stanek module |
| `ns.stanek.canPlaceFragment` | 0.50 | A — Stanek Gift augmentation; fragment requirements | Can place fragment — stanek module |
| `ns.stanek.placeFragment` | 5.00 | A — Stanek Gift augmentation; fragment requirements | Place fragment — stanek module |
| `ns.stanek.getFragment` | 2.00 | A — Stanek Gift augmentation; fragment requirements | Get fragment — stanek module |
| `ns.stanek.removeFragment` | 0.15 | A — Stanek Gift augmentation; fragment requirements | Remove fragment — stanek module |
| `ns.stanek.acceptGift` | 2.00 | P13 — gift acceptance eligibility | Accept gift — stanek module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.stanek.giftWidth`: `giftWidth(): number`
- `ns.stanek.giftHeight`: `giftHeight(): number`
- `ns.stanek.chargeFragment`: `chargeFragment(rootX: number, rootY: number): Promise<void>`
- `ns.stanek.fragmentDefinitions`: `fragmentDefinitions(): Fragment[]`
- `ns.stanek.activeFragments`: `activeFragments(): ActiveFragment[]`
- `ns.stanek.clearGift`: `clearGift(): void`
- `ns.stanek.canPlaceFragment`: `canPlaceFragment(rootX: number, rootY: number, rotation: number, fragmentId: number): boolean`
- `ns.stanek.placeFragment`: `placeFragment(rootX: number, rootY: number, rotation: number, fragmentId: number): boolean`
- `ns.stanek.getFragment`: `getFragment(rootX: number, rootY: number): ActiveFragment | undefined`
- `ns.stanek.removeFragment`: `removeFragment(rootX: number, rootY: number): boolean`
- `ns.stanek.acceptGift`: `acceptGift(): boolean`
