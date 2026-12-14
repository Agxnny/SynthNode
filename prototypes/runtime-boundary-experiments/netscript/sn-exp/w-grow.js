// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: one grow. Args: target, port, jobId, additionalMsec.
/** @param {NS} ns */
export async function main(ns) {
  const [target, port, job, delay] = ns.args;
  const mult = await ns.grow(target, { additionalMsec: Number(delay ?? 0) });
  ns.port.write(port, { kind: "grow", job, mult, end: performance.now() });
}
