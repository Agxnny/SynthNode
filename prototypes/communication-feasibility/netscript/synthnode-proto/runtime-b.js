// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
//
// Configuration B — minimal runtime with temporary agents. The persistent script references no
// telemetry Netscript functions. It launches short-lived agents (agent-telemetry.js and, less
// often, agent-reset.js) which report through a Netscript port and exit.
import { runtimeMain } from "./lib.js";

const TELEMETRY_AGENT = "synthnode-proto/agent-telemetry.js";
const RESET_AGENT = "synthnode-proto/agent-reset.js";
const RESET_INTERVAL_MS = 60000;

/** @param {NS} ns */
export async function main(ns) {
  let lastReset = null; // most recent agent-reset.js output
  let nextResetAt = 0;
  await runtimeMain(ns, {
    configuration: "B",
    startTelemetry(ctx, requestId) {
      const launchReset = Date.now() >= nextResetAt;
      if (launchReset) {
        nextResetAt = Date.now() + RESET_INTERVAL_MS;
        const rpid = ctx.ns.run(RESET_AGENT, 1, ctx.resultPort, requestId);
        if (!rpid) ctx.ns.print("reset agent could not start (insufficient RAM?)");
      }
      const pid = ctx.ns.run(TELEMETRY_AGENT, 1, ctx.resultPort, requestId);
      if (!pid) ctx.failTelemetry(requestId, "telemetry agent could not start (insufficient RAM or missing script)");
    },
    handlePortItem(ctx, item) {
      if (item.kind === "reset") {
        lastReset = { bitNode: item.bitNode, lastAugReset: item.lastAugReset, lastNodeReset: item.lastNodeReset, resetObservedAt: Date.now() };
      } else if (item.kind === "telemetry") {
        ctx.deliverTelemetry(item.requestId, { collectedBy: "agent", agentPid: item.pid, ...item.data, ...(lastReset || {}) });
      }
    },
  });
}
