// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Probe: program inventory. Args: port, requestId.
/** @param {NS} ns */
export async function main(ns) {
  const names = ["NUKE.exe", "BruteSSH.exe", "FTPCrack.exe", "relaySMTP.exe", "HTTPWorm.exe", "SQLInject.exe", "Formulas.exe", "DeepscanV1.exe", "AutoLink.exe"];
  ns.port.write(Number(ns.args[0] ?? 7001), { kind: "programs", id: ns.args[1], owned: names.filter((n) => ns.fileExists(n, "home")) });
}
