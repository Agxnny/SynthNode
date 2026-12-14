// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E7: start a mix of saved and temporary long-lived scripts for the reload test.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const r = {
    homeSaved: ns.exec("sn-exp/w-noop.js", "home", { temporary: false }, 600000, "saved-home"),
    homeTemp: ns.exec("sn-exp/w-noop.js", "home", { temporary: true }, 600000, "temp-home"),
    remoteSaved: ns.exec("sn-exp/w-noop.js", "foodnstuff", { temporary: false }, 600000, "saved-remote"),
    remoteTemp: ns.exec("sn-exp/w-noop.js", "foodnstuff", { temporary: true }, 600000, "temp-remote"),
  };
  save(ns, "mix", r);
}
