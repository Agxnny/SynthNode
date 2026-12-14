// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
// Harmless prototype worker: optionally waits, sums 1..n, reports through the result port.
// It spends nothing and changes no game state. Args: resultPort, jobId, n, delayMs.

/** @param {NS} ns */
export async function main(ns) {
  const [port, jobId, n, delayMs] = ns.args;
  const t0 = Date.now();
  if (delayMs > 0) await ns.sleep(delayMs);
  let total = 0;
  for (let i = 1; i <= n; i++) total += i;
  ns.writePort(port, JSON.stringify({ kind: "worker", jobId, ok: true, total, elapsedMs: Date.now() - t0 }));
}
