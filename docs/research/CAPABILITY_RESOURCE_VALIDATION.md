# Capability and resource validation matrix

Proposed follow-up experiments, not results. Run in disposable save when changing progression or assets; owner Steam save only for non-destructive approved checks. Record exact game build, script hashes, native RAM, logs, observed result and test environment.

| Test | Expected evidence |
|---|---|
| Fresh 8 GB boot | Kernel + serialized progression/player/topology probes fit; report actual RAM and startup time |
| Map serialization | Active SF levels, augmentation levels and source-file overrides survive JSON roundtrip, including empty/zero cases |
| Unknown capability | No mutation to test access; unsupported and locked distinguished; SF10 gate uses the active level (corrected 2026-12-14, see runtime boundary review §3) |
| Program acquisition | Root eligibility updates after program inventory changes; no premature target actions |
| RAM cache | Missing/invalid script cost 0 rejected; remeasure on version, epoch, artifact dependency or SF changes |
| Home pressure | Finite workers drain; critical probe/dispatch window remains possible; no unrelated process killed |
| Remote dispatch | Compare transient exec-only, scp+exec and persistent run+exec layouts, actual throughput and RAM on 8/16/32 GB home |
| Fragmentation | Reject oversized indivisible jobs; only shard semantically divisible workers |
| External player race | Player launches unrelated script after snapshot; game rejection handled, reservation reconciled |
| Partial launch | Simulated or harmless multi-host launch fails mid-plan; explicit partial result and bounded recovery |
| Ownership | Same path/different args, stale PID, modified file, unrelated process; no destructive cancellation |
| Port overflow | tryWrite refuses full port, no silent eviction; delayed results and timeout handled; collision reported |
| Wake behavior | Existing queued message and new write around nextWrite registration; periodic fallback prevents indefinite stall |
| Restart/reconnect | Reconcile runtime identity, active processes, expired plans and uncertain results before work |
| Game load | Temporary vs saved scripts, PID changes and opt-in autoexec with existing player setup preserved |
| Progression reset | Disposable save only; epoch invalidation, startup path and no replay of stale actions |
| Accounting | Compare actual reserved process RAM vs per-host total; no double-counted parent/child income |
| Scale | Increasing hosts/workers; measure real CPU, probe/dispatch latency and queue pressure, no arbitrary benchmark targets |
| UI status data | Desktop distinguishes unknown/locked/resource-constrained/stale/active; optional game panel does not consume result queue |

Acceptance of a production architecture requires observed evidence for critical bootstrap, remote launch, resource admission, ownership, IPC and restart paths. The test harness must fail with nonzero exit on assertion failure and preserve sanitized evidence. Simulations and live tests reported separately.
