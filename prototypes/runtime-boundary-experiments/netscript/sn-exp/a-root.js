// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Agent: open ports and NUKE where the player owns the programs. Args: port, requestId, ...hosts.
/** @param {NS} ns */
export async function main(ns) {
  const [port, id, ...hosts] = ns.args; const res = {};
  const has = (p) => ns.fileExists(p, "home");
  for (const host of hosts) {
    if (has("BruteSSH.exe")) ns.brutessh(host);
    if (has("FTPCrack.exe")) ns.ftpcrack(host);
    if (has("relaySMTP.exe")) ns.relaysmtp(host);
    if (has("HTTPWorm.exe")) ns.httpworm(host);
    if (has("SQLInject.exe")) ns.sqlinject(host);
    try { res[host] = ns.nuke(host); } catch (e) { res[host] = String(e).slice(0, 120); }
  }
  ns.port.write(Number(port ?? 7001), { kind: "root", id, res });
}
