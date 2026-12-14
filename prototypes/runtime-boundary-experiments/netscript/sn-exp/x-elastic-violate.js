// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E3b: calling exec without first growing the allocation must be stopped by the game's dynamic RAM check.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  ns.ramOverride(1.6);
  save(ns, "elastic-violate", { stage: "before exec", alloc: ns.self().ramUsage });
  const pid = ns.exec("sn-exp/w-noop.js", "home", { temporary: true });
  save(ns, "elastic-violate", { stage: "after exec (should not be reached)", pid });
}
