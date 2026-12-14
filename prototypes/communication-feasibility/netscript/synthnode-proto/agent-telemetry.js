// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
// Temporary telemetry agent for Configuration B. Collects a small telemetry set, writes it to the
// runtime's result port and exits. Args: resultPort, requestId.

/** @param {NS} ns */
export async function main(ns) {
  const [port, requestId] = ns.args;
  const data = {
    money: ns.getServerMoneyAvailable("home"),
    hackingLevel: ns.getHackingLevel(),
    homeMaxRam: ns.getServerMaxRam("home"),
    homeUsedRam: ns.getServerUsedRam("home"),
  };
  ns.writePort(port, JSON.stringify({ kind: "telemetry", requestId, pid: ns.pid, data }));
}
