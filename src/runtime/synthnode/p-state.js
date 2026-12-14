// synthnode:artifact — SynthNode probe: player statistics, available programs and reset information.
// Read-only. Args: resultPort, jobId.
import { report, jobArgs } from "./lib/report.js";

const PROGRAMS = ["BruteSSH.exe", "FTPCrack.exe", "relaySMTP.exe", "HTTPWorm.exe", "SQLInject.exe", "Formulas.exe", "AutoLink.exe", "DeepscanV1.exe", "DeepscanV2.exe", "ServerProfiler.exe"];

/** @param {NS} ns */
export async function main(ns) {
  const { port, jobId } = jobArgs(ns);
  const p = ns.getPlayer();
  const r = ns.getResetInfo();
  const programs = PROGRAMS.filter((f) => ns.fileExists(f, "home"));
  const data = {
    at: Date.now(),
    player: {
      money: p.money,
      hacking: p.skills.hacking,
      skills: p.skills,
      city: p.city,
      totalPlaytime: p.totalPlaytime,
      playtimeSinceLastAug: p.playtimeSinceLastAug,
      playtimeSinceLastBitnode: p.playtimeSinceLastBitnode,
      factions: p.factions.slice(0, 64),
    },
    reset: {
      currentNode: r.currentNode,
      lastAugReset: r.lastAugReset,
      lastNodeReset: r.lastNodeReset,
      ownedSF: Object.fromEntries(r.ownedSF),
      ownedAugmentations: Object.fromEntries(r.ownedAugs),
      bitNodeOptions: r.bitNodeOptions ? { sourceFileOverrides: Object.fromEntries(r.bitNodeOptions.sourceFileOverrides || new Map()) } : null,
    },
    programs,
  };
  await report(ns, port, { jobId, kind: "done", ok: true, data });
}
