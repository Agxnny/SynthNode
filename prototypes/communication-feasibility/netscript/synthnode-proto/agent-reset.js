// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
// Temporary reset/session agent for Configuration B. ns.getResetInfo() costs 1 GB, so it is kept
// out of the persistent runtime and out of the frequent telemetry agent. Args: resultPort, requestId.

/** @param {NS} ns */
export async function main(ns) {
  const [port, requestId] = ns.args;
  const r = ns.getResetInfo();
  ns.writePort(port, JSON.stringify({ kind: "reset", requestId, bitNode: r.currentNode, lastAugReset: r.lastAugReset, lastNodeReset: r.lastNodeReset }));
}
