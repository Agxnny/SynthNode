// synthnode:artifact — SynthNode agent: legitimate root acquisition with owned port openers.
// Opens ports with the programs the player owns, then runs NUKE.exe. The game enforces every
// requirement. Args: resultPort, jobId, comma-separated host list (chosen by the desktop).
import { report, jobArgs } from "./lib/report.js";

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId, rest } = jobArgs(ns);
  const hosts = String(rest[0]).split(",").filter((h) => h.length > 0).slice(0, 100);
  const has = (f) => ns.fileExists(f, "home");
  const openers = [
    ["BruteSSH.exe", (h) => ns.brutessh(h)],
    ["FTPCrack.exe", (h) => ns.ftpcrack(h)],
    ["relaySMTP.exe", (h) => ns.relaysmtp(h)],
    ["HTTPWorm.exe", (h) => ns.httpworm(h)],
    ["SQLInject.exe", (h) => ns.sqlinject(h)],
  ].filter(([f]) => has(f));
  const results = [];
  for (const host of hosts) {
    let opened = 0;
    let rooted = false;
    let error = "";
    try {
      for (const [, open] of openers) {
        if (open(host)) opened += 1;
      }
      rooted = ns.nuke(host);
    } catch (e) {
      error = String(e).slice(0, 160);
    }
    results.push({ host, opened, rooted, error });
  }
  await report(ns, port, { jobId, kind: "done", ok: true, data: { results } });
}
