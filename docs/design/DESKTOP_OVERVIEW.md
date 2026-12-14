# Desktop Overview Dashboard — design brief

Status: owner-approved direction; detailed layout is a reference for implementation planning. This dashboard is strictly outside Bitburner.

## Objective

Answer at a glance: how is the game progressing, what is automation doing, why, and what is blocking progress? Use the shared design system. Reference image: `references/desktop-overview.png` (supplied separately until committed).

## Layout

At reference width, a five-card row; financial performance and RAM panels in a roughly 60/40 split; full-width current strategy; modules and recent activity below in approximately equal columns. The page header includes title, concise description and historical time-range selector. On narrow windows wrap cards, stack panels and keep the status bar visible.

| Panel | Content and behavior |
|---|---|
| Wealth | Current player cash, formatted in game currency, change over selected interval when available. Not account net worth. |
| Income / sec | Observed income rate, measurement window and change; distinguish estimates from observed values. |
| Hacking level | Current level and change over selected interval. |
| Network RAM | Available RAM as the primary actionable figure, with total/used context; the reference image emphasizes total instead. |
| Uptime | Runtime or session duration, explicitly labeled; avoid conflating desktop uptime and game session. |
| Financial performance | Income and expenditure rates with explicit units; accumulated cash on separate labeled scale or separate chart. Time range, legend, gaps for missing data; no fabricated history. |
| RAM utilization | Total rooted execution capacity, used/free RAM; distinguish SynthNode-owned, unrelated and unknown allocations. Breakdown categories must reconcile to totals. |
| Current strategy | Objective, next action, reason, relevant constraints; progress only when measurable. Show advisory/paused/no-objective states. |
| Automation modules | Name, status, RAM where measured, concise explanation or unlock requirement. Link to module details. |
| Recent activity | Timestamp, severity/category and short meaningful event; link to full activity or decision detail. |

Illustrative data in concept: wealth $12.84m, income $48.25k/s, hacking 184, total 256 GB, used 171.4 GB, free 84.6 GB. These are fixture examples only. The generated concept's numbers and allocations need not reconcile; production data must.

## States and behavior

- First launch: guided connection/setup rather than empty dashboard.
- Deployment connected but runtime absent: distinguish channel states and show startup instructions.
- Synchronizing: skeleton or explicit loading; do not show missing values as zero.
- Early game: prioritize essential metrics and available objectives, explain missing history or locked features.
- Established game: full layout with live data and meaningful historical trends.
- Disconnected: retain last known snapshot labeled stale with last update; disable unsafe controls.
- Degraded: show missing or delayed components, reasons and recovery guidance.
- Paused/stopped: distinguish acknowledged state from pending transition; no misleading running indicators.

All metrics must come from runtime telemetry, observed execution or explicitly labeled derived calculations. Strategy explanations use structured engine decisions, not an LLM. No fake modules, simulated income or claims of working automation in production. A UI-only prototype may use clearly labeled mock data.

## Acceptance for a future UI implementation

Match the design system and overall visual hierarchy; readable at 1600×1000 and usable at 1024×720 with scaling; support all connection/data states; keyboard-accessible navigation and controls; no overlap or clipping; accurate units and reconciliation; global controls reflect actual state. Review screenshots in reference and minimum sizes. Desktop only; no Android or relay work.
