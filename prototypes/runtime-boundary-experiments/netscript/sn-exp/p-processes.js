// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: process inventory on given hosts with actual reserved RAM. Args: port, requestId, ...hosts.
/** @param {NS} ns */
export async function main(ns) {
  const [port, id, ...hosts] = ns.args; const out = [];
  for (const host of hosts) for (const p of ns.ps(host)) {
    const rs = ns.getRunningScript(p.pid);
    out.push({ host, pid: p.pid, file: p.filename, args: p.args, threads: p.threads, temporary: p.temporary, ramUsage: rs ? rs.ramUsage : null, parent: rs ? rs.parent : null });
  }
  ns.port.write(Number(port ?? 7001), { kind: "processes", id, out });
}
