# In-game status panel — design brief

Status: approved responsibility boundary; appearance and rendering feasibility pending implementation validation.

## Objective

Compact, optional, read-only operational visibility inside Bitburner. The full dashboard, configuration, charts, strategy and analytics remain strictly in the external desktop application. Reference image: `references/in-game-status-panel.png` (supplied separately until committed).

## Appearance

Approximately 280 logical pixels wide, content-driven height, dark charcoal background (#11151C), panel surface (#161B24), thin slate border (#2A3341), restrained teal (#2DD4BF), game-compatible typography. Placement must not obstruct normal game controls. Expanded and collapsed modes; hideable if supported by the legitimate UI mechanism. Reference logo is provisional.

Expanded layout:
- Header: SynthNode identity; collapse/hide controls.
- Health: desktop connection, runtime health, automation state, each with explicit textual status.
- Essentials: income/sec, managed RAM, active workers, active modules.
- Diagnostics: connection latency, runtime RAM, telemetry freshness.
- Footer: runtime version.

Collapsed layout: one compact row containing identity, connection and automation status, expand affordance. No charts, navigation, configuration, remote controls or strategy editor.

## Data and behavior

Consume already available cached runtime state; do not independently collect costly data merely for display. Target approximately one update per second, adjustable after measurement. Unavailable metrics show a dash or explicit unknown; stale values are marked. Disconnection does not imply automation is stopped. Closing, hiding, failure or termination of the panel must not interrupt automation. No mandatory UI during fresh-game bootstrap.

## Technical constraints and feasibility

Prototype measured a 2.60 GB minimal launching runtime in Bitburner 3.0.2. Browser window/document access was reported to cost 25 GB each; avoid integrating such dependencies into the persistent kernel. Investigate supported UI facilities (e.g. styled script logs or printRaw where available) against exact game version. No client modifications or RAM bypass. A separate optional script may be appropriate; its base RAM and incremental API costs must be measured. If no viable low-RAM option exists, defer or conditionally activate the panel. Floating placement and collapse controls are not guaranteed by current evidence.

## Acceptance for a future implementation

Verify on Steam and supported browser environments; record actual RAM and update overhead; demonstrate panel failure/closure does not affect runtime; verify live, stale, disconnected and unavailable states; preserve game controls and unrelated scripts. Do not implement desktop dashboard features in-game. Rendering approach remains an open technical decision.
