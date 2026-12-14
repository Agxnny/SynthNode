// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E7: process inventory snapshot on every rooted host. Args: label.
import { save, rootedHosts } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const out = [];
  for (const host of rootedHosts(ns)) for (const p of ns.ps(host)) {
    const rs = ns.getRunningScript(p.pid);
    out.push({ host, pid: p.pid, file: p.filename, args: p.args, temporary: p.temporary, ramUsage: rs && rs.ramUsage, parent: rs && rs.parent });
  }
  save(ns, "ps-" + ns.args[0], { at: Date.now(), self: ns.pid, out });
}
