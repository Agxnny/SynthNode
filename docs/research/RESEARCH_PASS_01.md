# Research pass 01 — communication feasibility

Status: preliminary research notes from design discussion, not independently reproduced tests. Revalidate against the actual installed game release before implementation.

## References to inspect
- Official Remote API: https://github.com/bitburner-official/bitburner-src/blob/dev/src/Documentation/doc/en/programming/remote_api.md
- Game releases: https://github.com/bitburner-official/bitburner-src/releases
- Netscript definitions: https://github.com/bitburner-official/bitburner-src/blob/dev/src/ScriptEditor/NetscriptDefinitions.d.ts
- Community runtime communication precedent (inspect license before reuse): https://github.com/aef123/bitburner-public-scripts

## Findings and hypotheses
The official WebSocket Remote API appears suitable for file deployment/readback and RAM calculations, not general game actions. A separate WebSocket initiated from Netscript is a candidate for live communication. Browser security policies, Electron differences, authentication primitives and game API versions require testing.

Target modern Bitburner 3.x provisionally; verify exact release and available endpoints. An 8 GB starting home and 1.6 GB base script RAM were discussed; validate these values. Candidate kernel budget <=2.5 GB, temporary probe <=2.5 GB, leaving >=3 GB workers; targets are not measurements. External math does not itself remove Netscript API RAM costs.

## Prototype acceptance evidence
Record game version/environment, official API connect, harmless file deploy/readback/hash verification, RAM calculation, runtime connection, credential rejection, version/session identification, telemetry and harmless action result. Measure actual RAM, reconnect after desktop restart, detect reset/session changes, test Steam and browser separately. Verify that an unrelated local client cannot silently pair. Record failures and unsupported cases.

No game execution or measurements have been performed in this research pass. Do not treat community examples as proof of current compatibility.

Follow-up: experimental results for these hypotheses are in [COMMUNICATION_FEASIBILITY_PROTOTYPE.md](COMMUNICATION_FEASIBILITY_PROTOTYPE.md).
