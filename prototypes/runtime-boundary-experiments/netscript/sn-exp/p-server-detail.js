// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: full server object via getServer. Args: port, requestId, host.
/** @param {NS} ns */
export async function main(ns) {
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "server", id: ns.args[1], s: ns.getServer(String(ns.args[2] ?? "home")) });
}
