// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E: combined worker (static 2.00 GB) launched with ramOverride per role; verify the dynamic check accepts it
// and that a role calling an unpaid function is stopped. Target n00dles (fresh save, level 1).
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const P = 7300; const h = ns.port.getHandle(P); h.clear(); const r = { staticRam: ns.getScriptRam("sn-exp/w-hgw.js", "home") };
  r.weakenPid = ns.exec("sn-exp/w-hgw.js", "foodnstuff", { ramOverride: 1.75, temporary: true }, "w", "n00dles", P, "ok-w");
  r.underpaidPid = ns.exec("sn-exp/w-hgw.js", "foodnstuff", { ramOverride: 1.6, temporary: true }, "w", "n00dles", P, "bad-w");
  const t = ns.getWeakenTime("n00dles") + 3000; const end = performance.now() + t; const got = [];
  while (performance.now() < end && got.length < 1) { while (!h.isEmpty()) got.push(h.read()); await ns.asleep(200); }
  r.reports = got;
  r.underpaidStillRunning = ns.isRunning(r.underpaidPid);
  save(ns, "hgw-override", r);
}
