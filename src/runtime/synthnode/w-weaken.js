// synthnode:artifact — SynthNode finite worker: one weaken operation, then exit.
// Args: resultPort, jobId, target, additionalMsec. Launched only by the SynthNode kernel.
import { report, jobArgs } from "./lib/report.js";

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId, rest } = jobArgs(ns);
  const target = String(rest[0]);
  const additionalMsec = Math.max(0, Number(rest[1]) || 0);
  const startedAt = Date.now();
  let value = 0;
  try {
    value = await ns.weaken(target, { additionalMsec });
  } catch (e) {
    await report(ns, port, { jobId, kind: "done", ok: false, error: String(e).slice(0, 200) });
    return;
  }
  await report(ns, port, { jobId, kind: "done", ok: true, data: { op: "weaken", target, value, threads: ns.self().threads, ms: Date.now() - startedAt } });
}
