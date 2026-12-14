// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E6: resource admission failure and partial multi-host launch, then rollback of owned launches only.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const free = (x) => ns.getServerMaxRam(x) - ns.getServerUsedRam(x);
  const r = { before: {} };
  for (const x of ["foodnstuff", "sigma-cosmetics", "joesguns"]) r.before[x] = free(x);
  // Simulated unrelated player activity: occupy most of sigma-cosmetics after the plan snapshot.
  const filler = ns.exec("sn-exp/w-noop.js", "sigma-cosmetics", { threads: Math.floor(free("sigma-cosmetics") / 1.6) - 1, temporary: true }, 60000);
  r.fillerPid = filler; r.afterFiller = free("sigma-cosmetics");
  const plan = [{ host: "foodnstuff", threads: 4 }, { host: "sigma-cosmetics", threads: 4 }, { host: "joesguns", threads: 4 }];
  r.results = plan.map((p) => ({ ...p, pid: ns.exec("sn-exp/w-noop.js", p.host, { threads: p.threads, temporary: true }, 60000, "plan-1") }));
  r.partial = r.results.some((x) => x.pid === 0) && r.results.some((x) => x.pid > 0);
  r.rollback = r.results.filter((x) => x.pid > 0).map((x) => ({ pid: x.pid, killed: ns.kill(x.pid) }));
  r.fillerKilled = ns.kill(filler);
  r.after = {};
  for (const x of ["foodnstuff", "sigma-cosmetics", "joesguns"]) r.after[x] = free(x);
  r.dup = { first: ns.exec("sn-exp/w-noop.js", "joesguns", { preventDuplicates: true, temporary: true }, 2000, "same"),
            second: ns.exec("sn-exp/w-noop.js", "joesguns", { preventDuplicates: true, temporary: true }, 2000, "same") };
  r.ramOverrideWorker = { pid: ns.exec("sn-exp/w-noop.js", "joesguns", { ramOverride: 1.6, temporary: true }, 1000) };
  save(ns, "partial", r);
}
