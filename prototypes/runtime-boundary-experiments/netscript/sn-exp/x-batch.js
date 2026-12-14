// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E: HWGW landing precision using additionalMsec, all four workers launched at the same moment.
// Args: batches, spacingMs, gapMs. Target n00dles. Threads are small; the goal is timing, not income.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const [batches, spacing, gap] = ns.args.map(Number); const P = 7400; const h = ns.port.getHandle(P); h.clear();
  const T = "n00dles"; const ht = ns.getHackTime(T), gt = ns.getGrowTime(T), wt = ns.getWeakenTime(T);
  const r = { hackTime: ht, growTime: gt, weakenTime: wt, planned: [], launchSkewMs: [] };
  const hosts = ["foodnstuff", "joesguns", "hong-fang-tea", "harakiri-sushi"];
  for (let b = 0; b < batches; b++) {
    const t0 = performance.now(); const land = wt + 200 + b * spacing;
    const jobs = [["sn-exp/w-hack.js", land - ht, "H"], ["sn-exp/w-weaken.js", land + gap - wt, "W1"], ["sn-exp/w-grow.js", land + 2 * gap - gt, "G"], ["sn-exp/w-weaken.js", land + 3 * gap - wt, "W2"]];
    jobs.forEach(([file, delay, tag], i) => {
      const pid = ns.exec(file, hosts[i], { temporary: true }, T, P, b + tag, Math.max(0, delay));
      r.planned.push({ job: b + tag, pid, plannedEnd: t0 + land + (tag === "H" ? 0 : tag === "W1" ? gap : tag === "G" ? 2 * gap : 3 * gap) });
    });
    r.launchSkewMs.push(performance.now() - t0);
  }
  const results = []; const deadline = performance.now() + wt + batches * spacing + 10000;
  while (results.length < batches * 4 && performance.now() < deadline) { while (!h.isEmpty()) results.push(h.read()); await ns.asleep(50); }
  const byJob = Object.fromEntries(results.map((x) => [x.job, x.end]));
  r.errorsMs = r.planned.map((p) => ({ job: p.job, errorMs: byJob[p.job] !== undefined ? Number((byJob[p.job] - p.plannedEnd).toFixed(1)) : null }));
  r.orderOk = []; for (let b = 0; b < batches; b++) { const e = ["H", "W1", "G", "W2"].map((t) => byJob[b + t]); r.orderOk.push(e.every((v, i) => v !== undefined && (i === 0 || v > e[i - 1]))); }
  save(ns, "batch", r);
}
