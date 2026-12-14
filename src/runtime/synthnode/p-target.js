// synthnode:artifact — SynthNode probe: analysis values for one hacking target. Read-only.
// Uses the game's own analysis functions. Args: resultPort, jobId, target.
import { report, jobArgs } from "./lib/report.js";

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId, rest } = jobArgs(ns);
  const target = String(rest[0]);
  const maxMoney = ns.getServerMaxMoney(target);
  const money = Math.max(1, ns.getServerMoneyAvailable(target));
  const data = {
    at: Date.now(),
    target,
    hackFractionPerThread: ns.hackAnalyze(target),
    growThreadsToMax: maxMoney > money ? ns.growthAnalyze(target, maxMoney / money) : 0,
    growThreadsDouble: ns.growthAnalyze(target, 2),
  };
  await report(ns, port, { jobId, kind: "done", ok: true, data });
}
