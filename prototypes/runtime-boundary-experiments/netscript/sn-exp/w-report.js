// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: reports start time through a port. Args: port, jobId, launchedAt, mode ("write"|"try"), holdMs.
/** @param {NS} ns */
export async function main(ns) {
  const [port, job, launchedAt, mode, holdMs] = ns.args; const startedAt = performance.now();
  const msg = { kind: "w", job, pid: ns.pid, launchedAt, startedAt };
  if (mode === "try") { const giveUpAt = performance.now() + 10000; while (!ns.port.tryWrite(port, msg) && performance.now() < giveUpAt) await ns.asleep(5); }
  else ns.port.write(port, msg);
  if (holdMs) await ns.asleep(holdMs);
}
