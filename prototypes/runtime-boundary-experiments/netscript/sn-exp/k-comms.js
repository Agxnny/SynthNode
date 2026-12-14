// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Kernel variant: communication only (no launcher). Expected 1.60 GB.
/** @param {NS} ns */
export async function main(ns) {
  const info = ns.ui.getGameInfo();
  const cfg = ns.read("sn-exp/config.txt");
  const h = ns.port.getHandle(7000);
  const sock = typeof WebSocket === "function" ? "ws-available" : "none";
  ns.print(JSON.stringify({ info, cfg: cfg.length, empty: h.isEmpty(), sock }));
  await ns.asleep(1);
}
