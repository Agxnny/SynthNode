// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: player snapshot via getPlayer. Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  const p = ns.getPlayer();
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "player", id: ns.args[1], money: p.money, skills: p.skills, factions: p.factions, city: p.city, karma: p.karma });
}
