# ns.grafting — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.grafting.getAugmentationGraftPrice` | 3.75 | P10 — BN10/SF10; New Tokyo, funds/prerequisites for graft | Get augmentation graft price — grafting module |
| `ns.grafting.getAugmentationGraftTime` | 3.75 | P10 — BN10/SF10; New Tokyo, funds/prerequisites for graft | Get augmentation graft time — grafting module |
| `ns.grafting.getGraftableAugmentations` | 5.00 | P10 — BN10/SF10; New Tokyo, funds/prerequisites for graft | Get graftable augmentations — grafting module |
| `ns.grafting.graftAugmentation` | 7.50 | P10 — BN10/SF10; New Tokyo, funds/prerequisites for graft | Graft augmentation — grafting module |
| `ns.grafting.waitForOngoingGrafting` | 0.00 | P10 — BN10/SF10; New Tokyo, funds/prerequisites for graft | Wait for ongoing grafting — grafting module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.grafting.getAugmentationGraftPrice`: `getAugmentationGraftPrice(augName: string): number`
- `ns.grafting.getAugmentationGraftTime`: `getAugmentationGraftTime(augName: string): number`
- `ns.grafting.getGraftableAugmentations`: `getGraftableAugmentations(): string[]`
- `ns.grafting.graftAugmentation`: `graftAugmentation(augName: string, focus?: boolean): boolean`
- `ns.grafting.waitForOngoingGrafting`: `waitForOngoingGrafting(): Promise<void>`
