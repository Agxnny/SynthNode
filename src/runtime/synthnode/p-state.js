// synthnode:artifact — SynthNode probe: player statistics and available programs.
// Read-only. Args: resultPort, jobId.
import { report, jobArgs } from "./lib/report.js";

const PROGRAMS = ["NUKE.exe", "BruteSSH.exe", "FTPCrack.exe", "relaySMTP.exe", "HTTPWorm.exe", "SQLInject.exe", "Formulas.exe", "AutoLink.exe", "DeepscanV1.exe", "DeepscanV2.exe", "ServerProfiler.exe"];

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId } = jobArgs(ns);
  const p = ns.getPlayer();
  const programs = PROGRAMS.filter((f) => ns.fileExists(f, "home"));
  const data = {
    at: Date.now(),
    player: {
      money: p.money,
      hacking: p.skills.hacking,
      skills: p.skills,
      exp: p.exp,
      city: p.city,
      totalPlaytime: p.totalPlaytime,
      playtimeSinceLastAug: p.playtimeSinceLastAug,
      playtimeSinceLastBitnode: p.playtimeSinceLastBitnode,
      factions: p.factions.slice(0, 64),
    },
    programs,
  };
  await report(ns, port, { jobId, kind: "done", ok: true, data });
}
