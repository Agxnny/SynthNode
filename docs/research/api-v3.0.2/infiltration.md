# ns.infiltration — v3.0.2

[Inventory and cost conventions](../BITBURNER_API_INVENTORY.md)

| Function | Incremental GB | Progression / state gate | Potential use |
|---|---:|---|---|
| `ns.infiltration.getPossibleLocations` | 0.00 | E — location/infiltration availability | Get possible locations — infiltration module |
| `ns.infiltration.getInfiltration` | 15.00 | E — location/infiltration availability | Get infiltration — infiltration module |

## Declaration signatures

First matching upstream signature; overloads not exhaustive. Missing matches require verification, not proof of removal.

- `ns.infiltration.getPossibleLocations`: `getPossibleLocations(): ILocation[]`
- `ns.infiltration.getInfiltration`: `getInfiltration(location: LocationName): InfiltrationLocation`
