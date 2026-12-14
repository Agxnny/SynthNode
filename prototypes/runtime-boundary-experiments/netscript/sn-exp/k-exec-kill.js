// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Kernel variant: exec + kill (launch and cancel owned work). Expected 3.40 GB.
/** @param {NS} ns */
export async function main(ns) {
  const info = ns.ui.getGameInfo();
  const cfg = ns.read("sn-exp/config.txt");
  const h = ns.port.getHandle(7000);
  const sock = typeof WebSocket === "function" ? "ws-available" : "none";
  ns.print(JSON.stringify({ info, cfg: cfg.length, empty: h.isEmpty(), sock }));
  await ns.asleep(1);
  const pid = ns.exec("sn-exp/w-noop.js", "home", { threads: 1, temporary: true });
  if (pid) ns.kill(pid);
}
