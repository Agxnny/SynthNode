# Decision 0002 — communication architecture

Status: proposed, pending feasibility evidence.

Separate official Remote API deployment from custom authenticated runtime messaging. Keep desktop strategy separate from local game execution. Prefer local-first, loopback-bound endpoints and minimal workers. Android communicates only with the desktop; optional self-hostable relay later.

Alternatives include a single custom channel or file-based polling. The dual-channel proposal offers repair access when the runtime fails, but adds complexity and compatibility risks. Validate actual API availability, RAM costs, authentication and reconnect behavior before acceptance.
