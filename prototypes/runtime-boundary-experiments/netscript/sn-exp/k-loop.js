// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E7: stand-in persistent kernel (non-temporary) used by the reload test. Records each start.
/** @param {NS} ns */
export async function main(ns) {
  ns.write("sn-exp/results/kloop-starts.txt", JSON.stringify({ at: Date.now(), pid: ns.pid }) + "\n", "a");
  while (true) await ns.asleep(1000);
}
