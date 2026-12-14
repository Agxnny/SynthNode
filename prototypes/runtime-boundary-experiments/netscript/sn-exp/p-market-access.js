// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: stock market access flags. Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "market", id: ns.args[1], wse: ns.stock.hasWseAccount(), tix: ns.stock.hasTixApiAccess(), s4: ns.stock.has4SData(), s4tix: ns.stock.has4SDataTixApi() });
}
