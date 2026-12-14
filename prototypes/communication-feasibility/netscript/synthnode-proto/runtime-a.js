// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
//
// Configuration A — combined runtime. One persistent script owns communication, telemetry
// collection and worker launch. Telemetry Netscript functions are referenced here, so their RAM is
// paid for the whole lifetime of the runtime.
import { runtimeMain } from "./lib.js";

/** Collect the prototype telemetry set directly. */
function collectTelemetry(ns) {
  const reset = ns.getResetInfo();
  return {
    collectedBy: "runtime",
    bitNode: reset.currentNode,
    lastAugReset: reset.lastAugReset,
    lastNodeReset: reset.lastNodeReset,
    money: ns.getServerMoneyAvailable("home"),
    hackingLevel: ns.getHackingLevel(),
    homeMaxRam: ns.getServerMaxRam("home"),
    homeUsedRam: ns.getServerUsedRam("home"),
  };
}

/** @param {NS} ns */
export async function main(ns) {
  await runtimeMain(ns, {
    configuration: "A",
    startTelemetry(ctx, requestId) {
      ctx.deliverTelemetry(requestId, collectTelemetry(ctx.ns));
    },
  });
}
