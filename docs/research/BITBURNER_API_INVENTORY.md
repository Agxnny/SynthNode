# Bitburner 3.0.2 Netscript API inventory

Research baseline: 2026-12-15. Pinned upstream stable tag v3.0.2 (2026-11-30), not dev. 552 RAM-tree entries, including internal/advanced entries. Source-derived, not live-tested function by function. Costs are incremental GB per distinct function per thread, not standalone script totals. Base 1.60 GB; document/window 25 GB each; static cap 1024 GB. Singularity costs are base in BN4, otherwise ×16 at active SF4.1, ×4 at SF4.2, ×1 at SF4.3; no access without BN4/active SF4. Gate labels are conservative namespace/action flags, not complete per-call predicates. Catalog exceptions, argument/state requirements and deprecations require handler review. Never bypass progression or RAM restrictions.

Sources: [RAM tree](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/Netscript/RamCostGenerator.ts), [public declarations](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/ScriptEditor/NetscriptDefinitions.d.ts), [runtime handlers](https://github.com/bitburner-official/bitburner-src/tree/v3.0.2/src/NetscriptFunctions), [core handlers](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/NetscriptFunctions.ts), [static RAM analysis](https://github.com/bitburner-official/bitburner-src/blob/v3.0.2/src/Script/RamCalculations.ts). API identifiers, signatures and numeric costs are upstream interface facts; purpose labels are preliminary SynthNode annotations. See [capability review](BITBURNER_API_CAPABILITY_REVIEW.md).

Verification 2026-12-14: all 552 identifiers and incremental costs were compared by script against `RamCostGenerator.ts` at v3.0.2 with no differences; one gate label (sleeve) was corrected. See [runtime boundary review §3](RUNTIME_BOUNDARY_REVIEW.md#3-identified-inaccuracies-and-omissions).

**Gate flags:** O ordinary; E state/economic prerequisite; D discovery; P progression; H Hacknet server mode; S stock; G gang; B Bladeburner; A augmentation; C/CW/CO corporation/sub-API; F Formulas.exe; DN Darknet; X excluded.

- [corporation (63)](api-v3.0.2/corporation.md)
- [hacknet (21)](api-v3.0.2/hacknet.md)
- [stock (29)](api-v3.0.2/stock.md)
- [singularity (65)](api-v3.0.2/singularity.md)
- [format (5)](api-v3.0.2/format.md)
- [cloud (9)](api-v3.0.2/cloud.md)
- [port (9)](api-v3.0.2/port.md)
- [gang (26)](api-v3.0.2/gang.md)
- [go (9)](api-v3.0.2/go.md)
- [go.analysis (10)](api-v3.0.2/go-analysis.md)
- [go.cheat (6)](api-v3.0.2/go-cheat.md)
- [dnet (24)](api-v3.0.2/dnet.md)
- [bladeburner (41)](api-v3.0.2/bladeburner.md)
- [infiltration (2)](api-v3.0.2/infiltration.md)
- [codingcontract (8)](api-v3.0.2/codingcontract.md)
- [sleeve (22)](api-v3.0.2/sleeve.md)
- [stanek (11)](api-v3.0.2/stanek.md)
- [ui (23)](api-v3.0.2/ui.md)
- [grafting (5)](api-v3.0.2/grafting.md)
- [core (111)](api-v3.0.2/core.md)
- [heart (1)](api-v3.0.2/heart.md)
- [formulas (3)](api-v3.0.2/formulas.md)
- [formulas.reputation (5)](api-v3.0.2/formulas-reputation.md)
- [formulas.skills (2)](api-v3.0.2/formulas-skills.md)
- [formulas.hacking (10)](api-v3.0.2/formulas-hacking.md)
- [formulas.hacknetNodes (6)](api-v3.0.2/formulas-hacknetNodes.md)
- [formulas.hacknetServers (8)](api-v3.0.2/formulas-hacknetServers.md)
- [formulas.gang (7)](api-v3.0.2/formulas-gang.md)
- [formulas.work (6)](api-v3.0.2/formulas-work.md)
- [formulas.bladeburner (1)](api-v3.0.2/formulas-bladeburner.md)
- [formulas.dnet (4)](api-v3.0.2/formulas-dnet.md)
