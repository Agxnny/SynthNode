// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: progression facts via getResetInfo. Maps are converted explicitly. Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  const r = ns.getResetInfo();
  const out = { kind: "progression", id: ns.args[1], currentNode: r.currentNode, lastAugReset: r.lastAugReset, lastNodeReset: r.lastNodeReset,
    activeSF: [...r.ownedSF.entries()], augs: [...r.ownedAugs.entries()], options: r.bitNodeOptions };
  ns.port.write(Number(ns.args[0] ?? 7001), out);
}
