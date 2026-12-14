// synthnode:artifact — SynthNode probe: reset information (BitNode, reset times, active Source-Files).
// Read-only; run on runtime start and occasionally, since this changes only at resets. Args: resultPort, jobId.
import { report, jobArgs } from "./lib/report.js";

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId } = jobArgs(ns);
  const r = ns.getResetInfo();
  const data = {
    at: Date.now(),
    currentNode: r.currentNode,
    lastAugReset: r.lastAugReset,
    lastNodeReset: r.lastNodeReset,
    ownedSF: Object.fromEntries(r.ownedSF),
    augmentationCount: r.ownedAugs.size,
  };
  await report(ns, port, { jobId, kind: "done", ok: true, data });
}
