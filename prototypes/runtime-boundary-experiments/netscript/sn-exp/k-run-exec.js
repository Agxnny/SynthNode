// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Kernel variant: run + exec (architecture B as previously estimated). Expected 3.90 GB.
/** @param {NS} ns */
export async function main(ns) {
  const info = ns.ui.getGameInfo();
  const cfg = ns.read("sn-exp/config.txt");
  const h = ns.port.getHandle(7000);
  const sock = typeof WebSocket === "function" ? "ws-available" : "none";
  ns.print(JSON.stringify({ info, cfg: cfg.length, empty: h.isEmpty(), sock }));
  await ns.asleep(1);
  ns.run("sn-exp/w-noop.js", { threads: 1, temporary: true });
  ns.exec("sn-exp/w-noop.js", "home", { threads: 1, temporary: true });
}
