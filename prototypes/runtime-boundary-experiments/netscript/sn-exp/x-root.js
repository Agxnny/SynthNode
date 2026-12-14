// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// Fixture: root every reachable server whose port requirement the player can meet (fresh save: 0-port hosts).
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const seen = new Set(["home"]); const queue = ["home"]; const hosts = [];
  while (queue.length) {
    const host = queue.shift();
    let rooted = ns.hasRootAccess(host);
    if (!rooted && ns.getServerNumPortsRequired(host) === 0) { ns.nuke(host); rooted = ns.hasRootAccess(host); }
    hosts.push({ host, rooted, maxRam: ns.getServerMaxRam(host), ports: ns.getServerNumPortsRequired(host), level: ns.getServerRequiredHackingLevel(host) });
    for (const next of ns.scan(host)) if (!seen.has(next)) { seen.add(next); queue.push(next); }
  }
  save(ns, "topology", { hosts, rootedRam: hosts.filter((h) => h.rooted).reduce((a, h) => a + h.maxRam, 0) });
}
