// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Kernel variant: references exec, kill and getResetInfo but declares a syntactic ramOverride as its
// first statement. Static allocation is the override; the dynamic check still charges every call.
/** @param {NS} ns */
export async function main(ns) {
  ns.ramOverride(1.6);
  const info = ns.ui.getGameInfo();
  const cfg = ns.read("sn-exp/config.txt");
  const h = ns.port.getHandle(7000);
  const sock = typeof WebSocket === "function" ? "ws-available" : "none";
  ns.print(JSON.stringify({ info, cfg: cfg.length, empty: h.isEmpty(), sock }));
  await ns.asleep(1);
  if (ns.args[0] === "never") {
    const pid = ns.exec("sn-exp/w-noop.js", "home");
    ns.kill(pid);
    ns.print(ns.getResetInfo().currentNode);
  }
}
