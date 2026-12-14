# Desktop design system and application shell

Status: approved visual direction; implementation details and accessibility verification pending.

## Visual identity

Modern dark industrial operations console: flat cool-toned surfaces, thin borders, compact panels, restrained teal, no decorative glow or glass effects. Professional rather than a simulated hacking terminal. The concept logo is provisional.

| Token | Hex |
|---|---|
| Background | #0D1015 |
| Sidebar | #11151C |
| Panel | #161B24 |
| Elevated surface | #1C2330 |
| Border | #2A3341 |
| Accent | #2DD4BF |
| Primary text | #E8EDF4 |
| Secondary text | #9BA7B7 |
| Muted text | #657286 |
| Healthy | #22C55E |
| Processing | #38BDF8 |
| Warning | #F59E0B |
| Error | #EF4444 |
| Suspended | #A78BFA |
| Inactive | #64748B |
| Financial gain | #34D399 |
| Financial loss | #FB7185 |

Use text/icons alongside color. Check contrast at actual sizes; muted colors are not automatically suitable for essential text. Use consistent outlined icons. Dark theme first, optional light theme later.

Typography: Inter for headings, navigation, labels and controls; JetBrains Mono for numbers, hostnames and logs. Verify redistribution licenses and retain notices before bundling. Suggested logical sizes: page title 24, section 18, panel heading 14, main metric 28–32, secondary metric 18–22, body 14, table 13, status bar 12.

## Shell geometry

| Element | Logical pixels |
|---|---:|
| Reference window | 1600 × 1000 |
| Minimum window | 1024 × 720 |
| Title bar | 40 |
| Sidebar expanded / collapsed | 220 / 56 |
| Status bar | 28 |
| Content padding | 24 |
| Panel gap | 16 |
| Corner radius | 6 |
| Border | 1 |

These are design targets, not physical pixels. Respect OS scaling, keyboard focus, screen readers, native window controls and resizing. At smaller widths wrap cards and stack panels; permit vertical scrolling without hiding global controls. Do not clip essential values. Contextual right inspector closed by default; use an overlay or alternate layout when space is constrained.

## Shell content

Title bar: SynthNode identity, current BitNode, verified connection state, automation state, notifications/settings and window controls. Do not claim connection verification from a socket alone.

Sidebar: General (Overview); Operations (Network, Resources, Hacking); Economy (Finances, Infrastructure, Hacknet); Progression (Player, Factions, Augmentations, BitNodes); Automation (Modules, Strategy); Analysis (Analytics, Activity); System (Connections, Settings). Specialized game systems appear when supported and relevant; optional locked-system visibility. Unimplemented pages must be explicitly unavailable, not fake functional controls.

Status bar: game connectivity, runtime health, latency, telemetry freshness, global Run/Pause/Stop. Separate transport, authentication, runtime health and automation states. Pause stops new scheduling and drains/reconciles safe work. Stop terminates only owned work according to shutdown rules. Never claim completion until acknowledged; disconnected requests must not silently queue dangerous actions.

## Components and interaction

Reusable metric cards, time-series charts, allocation bars, tables, badges, progress indicators, event feed, decision panel, inspector, forms and empty states. Metrics link to relevant implemented pages. Tables support keyboard navigation, search, sort and filter where useful. Charts expose units, time range, hover values and missing-data gaps. Inspector shows details without losing page context. Use clear disabled-state explanations and accessible focus indicators. Advanced settings are progressively disclosed; no paid tiers.

Connection onboarding must explain manual runtime startup and recovery when required. No account or mobile device required. Do not hardcode example values in operational screens.
