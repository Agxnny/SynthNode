// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: ordinary network topology and capacity (BFS from home). Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  const seen = new Set(["home"]); const queue = ["home"]; const hosts = [];
  while (queue.length) {
    const host = queue.shift();
    hosts.push({ host, root: ns.hasRootAccess(host), maxRam: ns.getServerMaxRam(host), usedRam: ns.getServerUsedRam(host),
      ports: ns.getServerNumPortsRequired(host), level: ns.getServerRequiredHackingLevel(host) });
    for (const next of ns.scan(host)) if (!seen.has(next)) { seen.add(next); queue.push(next); }
  }
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "topology", id: ns.args[1], hosts });
}
