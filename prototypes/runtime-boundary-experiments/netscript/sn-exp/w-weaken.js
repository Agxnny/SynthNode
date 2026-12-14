// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: one weaken. Args: target, port, jobId, additionalMsec.
/** @param {NS} ns */
export async function main(ns) {
  const [target, port, job, delay] = ns.args;
  const by = await ns.weaken(target, { additionalMsec: Number(delay ?? 0) });
  ns.port.write(port, { kind: "weaken", job, by, end: performance.now() });
}
