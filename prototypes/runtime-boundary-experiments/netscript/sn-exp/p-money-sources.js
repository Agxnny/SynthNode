// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: income accounting via getMoneySources. Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "money", id: ns.args[1], m: ns.getMoneySources() });
}
