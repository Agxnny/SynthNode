// synthnode:artifact — SynthNode probe: ordinary network topology, root access, RAM and processes.
// Read-only. Discovers hosts by breadth-first ns.scan from home (what the player can reach in game);
// it does not use the Remote API's server list. Args: resultPort, jobId.
import { report, jobArgs } from "./lib/report.js";

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId } = jobArgs(ns);
  const at = Date.now();
  const seen = new Set(["home"]);
  const order = ["home"];
  const parents = { home: "" };
  for (let i = 0; i < order.length; i++) {
    for (const next of ns.scan(order[i])) {
      if (!seen.has(next)) {
        seen.add(next);
        parents[next] = order[i];
        order.push(next);
      }
    }
  }
  const hosts = order.map((hostname) => {
    const rooted = ns.hasRootAccess(hostname);
    return {
      hostname,
      parent: parents[hostname],
      rooted,
      maxRam: ns.getServerMaxRam(hostname),
      usedRam: ns.getServerUsedRam(hostname),
      portsRequired: ns.getServerNumPortsRequired(hostname),
      requiredHackingLevel: ns.getServerRequiredHackingLevel(hostname),
      maxMoney: ns.getServerMaxMoney(hostname),
      money: ns.getServerMoneyAvailable(hostname),
      minSecurity: ns.getServerMinSecurityLevel(hostname),
      security: ns.getServerSecurityLevel(hostname),
      growth: ns.getServerGrowth(hostname),
      hackTime: ns.getHackTime(hostname),
      growTime: ns.getGrowTime(hostname),
      weakenTime: ns.getWeakenTime(hostname),
      processes: rooted || hostname === "home"
        ? ns.ps(hostname).map((p) => ({ pid: p.pid, filename: p.filename, threads: p.threads, args: p.args.slice(0, 4), temporary: !!p.temporary }))
        : [],
    };
  });
  await report(ns, port, { jobId, kind: "done", ok: true, data: { at, hosts } });
}
