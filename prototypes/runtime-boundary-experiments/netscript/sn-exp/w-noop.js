// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: does nothing. Expected 1.60 GB.
/** @param {NS} ns */
export async function main(ns) { await ns.asleep(Number(ns.args[0] ?? 0)); }
