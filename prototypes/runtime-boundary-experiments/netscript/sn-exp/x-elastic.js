// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E3: runtime ns.ramOverride growth and shrink limits for a kernel that starts at 1.60 GB.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  ns.ramOverride(1.6);
  const r = { staticAllocation: ns.self().ramUsage, dynamicAtStart: ns.self().dynamicRamUsage };
  r.growTo2_9 = ns.ramOverride(2.9);
  const pid = ns.exec("sn-exp/w-noop.js", "home", { temporary: true }, 3000);
  r.execPid = pid;
  r.afterExec = { alloc: ns.self().ramUsage, dynamic: ns.self().dynamicRamUsage };
  r.shrinkBelowDynamic = ns.ramOverride(1.6);
  r.growBeyondHost = ns.ramOverride(1000);
  r.growTo3_4 = ns.ramOverride(3.4);
  r.killOwned = ns.kill(pid);
  r.afterKill = { alloc: ns.self().ramUsage, dynamic: ns.self().dynamicRamUsage };
  r.shrinkTo3_4Again = ns.ramOverride(3.4);
  r.shrinkTo2_9 = ns.ramOverride(2.9);
  save(ns, "elastic", r);
}
