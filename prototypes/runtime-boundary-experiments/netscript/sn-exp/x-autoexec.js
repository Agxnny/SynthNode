// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E7: autoexec marker. Records how it was started on game load.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const me = ns.self();
  save(ns, "autoexec", { at: Date.now(), pid: ns.pid, temporary: me.temporary, args: ns.args, homeProcesses: ns.ps("home").map((p) => [p.pid, p.filename, p.temporary]) });
}
