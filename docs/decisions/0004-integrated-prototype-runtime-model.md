# Decision 0004 — integrated prototype runtime model

Status: proposed, 2026-12-14. The requirements come from the owner's specification "SynthNode — Integrated Desktop and Runtime Prototype" (section 3, "owner-approved architectural requirements"). This record describes how the integrated prototype implements them. It becomes accepted only when the owner approves it.

## Decision

- A persistent in-game kernel (`synthnode/kernel.js`) launches every SynthNode script with `ns.exec`, on home and on rooted remote hosts, and ends them with `ns.kill`. Its game-measured static RAM is **3.40 GB** (1.6 base + 1.3 exec + 0.5 kill) on Bitburner 3.0.2.
- Every other capability is a temporary probe or agent, or a finite worker that performs one operation and exits. No dynamic RAM overrides.
- The desktop is authoritative for strategy and authorisation and sends execution plans. The kernel validates each plan (session, expiry, allowlisted script ids, hosts, threads, automation state) and executes it. There is no arbitrary code path.
- When the authenticated connection is lost, the kernel stops managed automation: it rejects new plans, kills every SynthNode job it started, and keeps only the socket and the retry timer. It never continues or repeats plans while disconnected. The desktop reconciles the game state (query, probes, leftover cleanup) before any new plan.
- The official Remote API is used for deployment and native RAM measurement only. The runtime has its own authenticated WebSocket (protocol v1, HMAC-SHA256 challenge-response, HKDF session keys, per-frame MACs).

## Relation to earlier proposals

This supersedes the parts of the following that conflict with the owner's requirements:

- The architecture overview's "a disconnected runtime should retain safe basic operation where practical". The owner's requirement is fail-closed: managed automation stops on disconnect.
- Proposals in `docs/research/RUNTIME_BOUNDARY_REVIEW.md` (D1–D11) that kept launching in short-lived agents to keep the kernel smaller.

Decision 0002 (dual-channel communication) is implemented as proposed and remains "proposed" until the owner accepts it.

## Consequences

- A fresh 8 GB home holds the kernel (3.40 GB) plus up to 4.6 GB of probes or agents. The largest home-run probe is 3.00 GB (network); larger probes (target analysis, 3.80 GB) run on rooted remote hosts when home is too small.
- In a background browser tab, timer throttling can delay heartbeats. A long delay ends the session and stops automation (fail-closed). The Steam (Electron) build is not throttled.
- Hack, grow and weaken take effect only when they complete. Killing a worker before then has no effect on the game, so stopping is always safe. Rooting a server cannot be undone, but it is harmless.
