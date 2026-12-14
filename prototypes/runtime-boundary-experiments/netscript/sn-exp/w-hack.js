// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: one hack, reports amount. Args: target, port, jobId, additionalMsec.
/** @param {NS} ns */
export async function main(ns) {
  const [target, port, job, delay] = ns.args;
  const amount = await ns.hack(target, { additionalMsec: Number(delay ?? 0) });
  ns.port.write(port, { kind: "hack", job, amount, end: performance.now() });
}
