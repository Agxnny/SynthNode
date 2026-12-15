// synthnode:artifact — SynthNode optional in-game status panel (read-only).
//
// Renders a compact text status into this script's tail window using supported Netscript UI
// functions (ns.ui.openTail, setTailTitle, resizeTail, clearLog, print; all 0 GB). It reads the
// kernel's cached status with port.peek (never consuming it), collects no game data of its own and
// sends nothing. Closing or killing the panel does not affect the kernel or automation.
// Args: statusPort.

const STALE_MS = 3000;

/** @param {NS} ns */
export async function main(ns) {
  ns.disableLog("ALL");
  const statusPort = Number(ns.args[0]) || 0;
  if (!statusPort) {
    ns.tprint("SynthNode panel: start it from SynthNode Desktop (Settings > In-game panel).");
    return;
  }
  ns.ui.openTail();
  ns.ui.setTailTitle("SynthNode");
  ns.ui.resizeTail(300, 270);
  const handle = ns.port.getHandle(statusPort);
  for (;;) {
    const s = handle.peek();
    ns.clearLog();
    const lines = render(s, Date.now());
    for (const line of lines) ns.print(line);
    await ns.asleep(1000);
  }
}

const C = { reset: "\u001b[0m", ok: "\u001b[32m", warn: "\u001b[33m", bad: "\u001b[31m", dim: "\u001b[90m", accent: "\u001b[36m" };

export function render(s, now) {
  if (!s || s.sn !== 1 || typeof s.at !== "number") {
    return [`${C.bad}Runtime: not running${C.reset}`, `${C.dim}Start it with: run synthnode/kernel.js${C.reset}`];
  }
  if (s.ended) {
    const why = s.lastShutdown ? " (" + s.lastShutdown + ")" : "";
    return [`${C.warn}Runtime: stopped${C.reset}${why}`, `${C.dim}Start it with: run synthnode/kernel.js${C.reset}`];
  }
  const stale = now - s.at > STALE_MS;
  const v = (x) => (x === null || x === undefined || x === "" ? "—" : String(x));
  const conn = s.authenticated ? `${C.ok}connected${C.reset}` : s.phase === "pairing" ? `${C.warn}waiting for pairing${C.reset}` : `${C.warn}${v(s.phase)}${C.reset}`;
  const auto = s.automation === "running" ? `${C.ok}running${C.reset}` : s.automation === "paused" ? `${C.warn}paused${C.reset}` : `${C.dim}stopped${C.reset}`;
  return [
    `${C.accent}SynthNode${C.reset}  ${stale ? C.bad + "STALE (kernel not updating)" + C.reset : C.dim + "live" + C.reset}`,
    `Game ID     ${v(s.gameSystemId)}`,
    `Desktop     ${v(s.desktopSystemId)}`,
    `Connection  ${conn}`,
    `Auth        ${s.authenticated ? C.ok + "verified" + C.reset : C.warn + "not authenticated" + C.reset}`,
    `Runtime     ${stale ? C.bad + "unresponsive" + C.reset : C.ok + "healthy" + C.reset}`,
    `Automation  ${auto}`,
    `Jobs        ${v(s.jobs)}   worker threads ${v(s.workers)}`,
    `Kernel RAM  ${s.kernelRam ? s.kernelRam.toFixed(2) + " GB" : "—"}`,
    `Latency     ${typeof s.latencyMs === "number" ? s.latencyMs + " ms" : "—"}`,
    `${C.dim}runtime ${v(s.version)}${s.lastShutdown ? "  last stop: " + s.lastShutdown : ""}${C.reset}`,
  ];
}
