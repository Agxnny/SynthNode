// synthnode:artifact — SynthNode runtime library. Deployed and verified by SynthNode Desktop.
//
// Result reporting for workers, probes and agents. References no chargeable Netscript functions.
// Writes use tryWrite with bounded retry so that a burst of results is not silently evicted from
// a full port (Bitburner's write() evicts the oldest entry; measured in E2/E5).

/**
 * @param {NS} ns
 * @param {number} port
 * @param {object} item  { jobId, kind, ok, data, error }
 */
export async function report(ns, port, item) {
  const handle = ns.port.getHandle(port);
  const payload = { sn: 1, ...item };
  for (let i = 0; i < 400; i++) {
    if (handle.tryWrite(payload)) return true;
    await ns.asleep(10 + Math.min(i, 40));
  }
  return false; // the kernel treats a missing result as a lost job and reconciles
}

/** Standard argument layout: [resultPort, jobId, ...rest]. */
export function jobArgs(ns) {
  return { port: Number(ns.args[0]), jobId: String(ns.args[1]), rest: ns.args.slice(2) };
}
