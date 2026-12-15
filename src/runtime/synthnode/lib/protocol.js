// synthnode:artifact — SynthNode runtime library. Deployed and verified by SynthNode Desktop.
//
// Pure validation helpers for the runtime channel (protocol v1). No Netscript references (0 GB).
// Keep in sync with SynthNode.Protocol on the desktop side and docs/architecture/PROTOCOL.md.

export const PROTOCOL_VERSION = 1;
export const RUNTIME_VERSION = "0.1.0";
export const MAX_MESSAGE_CHARS = 262144;
export const MAX_PLAN_STEPS = 400;
export const MAX_THREADS = 1000000;

export const CONFIG_FILE = "synthnode/config.txt";
export const IDENTITY_FILE = "synthnode/identity.txt";
export const CREDENTIAL_FILE = "synthnode/credential.txt";
export const KERNEL_FILE = "synthnode/kernel.js";
export const PANEL_FILE = "synthnode/panel.js";

export const ID_PATTERN = /^[A-Za-z0-9_.:-]{1,80}$/;
export const HOST_PATTERN = /^[A-Za-z0-9_.-]{1,64}$/;
export const SYSTEM_ID_PATTERN = /^[A-Za-z0-9][A-Za-z0-9 _.-]{0,31}$/;

/**
 * Allowlisted executables. The desktop names a script id; the kernel maps it to a fixed file and
 * builds the argument list itself. No file name, function name or code is taken from the desktop.
 * kind: worker = productive game action, agent = state-changing helper, probe = read-only report.
 */
export const SCRIPTS = Object.freeze({
  "w.hack": { file: "synthnode/w-hack.js", kind: "worker", target: true },
  "w.grow": { file: "synthnode/w-grow.js", kind: "worker", target: true },
  "w.weaken": { file: "synthnode/w-weaken.js", kind: "worker", target: true },
  "a.root": { file: "synthnode/a-root.js", kind: "agent", hostList: true },
  "p.network": { file: "synthnode/p-network.js", kind: "probe" },
  "p.state": { file: "synthnode/p-state.js", kind: "probe" },
  "p.reset": { file: "synthnode/p-reset.js", kind: "probe" },
  "p.target": { file: "synthnode/p-target.js", kind: "probe", target: true },
});

/** Parse the desktop-written configuration document. Returns { error } or the config. */
export function parseConfig(text) {
  let doc;
  try {
    doc = JSON.parse(text);
  } catch {
    return { error: "configuration file is missing or not valid JSON; deploy SynthNode from the desktop application" };
  }
  if (!doc || doc.owner !== "synthnode" || doc.format !== 1) return { error: "configuration file is not a SynthNode v1 configuration" };
  if (typeof doc.url !== "string" || !/^ws:\/\/(127\.0\.0\.1|localhost|\[::1\]):\d{1,5}\/runtime$/.test(doc.url)) {
    return { error: "configuration url must be a loopback ws:// endpoint ending in /runtime" };
  }
  const resultPort = Number(doc.resultPort);
  const statusPort = Number(doc.statusPort);
  if (!Number.isInteger(resultPort) || resultPort < 1 || resultPort > 1e6) return { error: "resultPort invalid" };
  if (!Number.isInteger(statusPort) || statusPort < 1 || statusPort > 1e6 || statusPort === resultPort) return { error: "statusPort invalid" };
  return { url: doc.url, resultPort, statusPort, deploymentId: typeof doc.deploymentId === "string" ? doc.deploymentId : "" };
}

/** Validate a plan body. Returns { ok: true } or { ok: false, code, message }. */
export function validatePlan(plan, ctx) {
  const bad = (code, message) => ({ ok: false, code, message });
  if (!plan || typeof plan.id !== "string" || !ID_PATTERN.test(plan.id)) return bad("invalid_id", "plan id missing or malformed");
  if (plan.session !== ctx.connectionId) return bad("stale_session", "plan belongs to another session");
  if (typeof plan.expiresAt !== "number" || plan.expiresAt < ctx.now) return bad("expired", "plan expired or has no expiry");
  if (!Array.isArray(plan.steps) || plan.steps.length < 1 || plan.steps.length > MAX_PLAN_STEPS) {
    return bad("invalid_steps", `plan must have 1-${MAX_PLAN_STEPS} steps`);
  }
  const seen = new Set();
  for (const step of plan.steps) {
    if (!step || typeof step.id !== "string" || !ID_PATTERN.test(step.id) || seen.has(step.id)) return bad("invalid_step", "step id missing, malformed or duplicated");
    seen.add(step.id);
    const def = SCRIPTS[step.script];
    if (!def || !Object.prototype.hasOwnProperty.call(SCRIPTS, step.script)) return bad("unsupported_script", `step ${step.id}: script is not allowlisted`);
    if (def.kind !== "probe" && ctx.automation !== "running") return bad("automation_" + ctx.automation, `automation is ${ctx.automation}; only probes are accepted`);
    if (typeof step.host !== "string" || !HOST_PATTERN.test(step.host)) return bad("invalid_host", `step ${step.id}: host invalid`);
    if (!Number.isInteger(step.threads) || step.threads < 1 || step.threads > MAX_THREADS) return bad("invalid_threads", `step ${step.id}: threads invalid`);
    if (def.kind === "probe" && step.threads !== 1) return bad("invalid_threads", `step ${step.id}: probes run with one thread`);
    if (def.target && (typeof step.target !== "string" || !HOST_PATTERN.test(step.target))) return bad("invalid_target", `step ${step.id}: target invalid`);
    if (def.hostList) {
      if (!Array.isArray(step.hosts) || step.hosts.length < 1 || step.hosts.length > 100 || !step.hosts.every((h) => typeof h === "string" && HOST_PATTERN.test(h))) {
        return bad("invalid_hosts", `step ${step.id}: hosts invalid`);
      }
    }
    const delay = step.delayMs ?? 0;
    if (!Number.isInteger(delay) || delay < 0 || delay > 3600000) return bad("invalid_delay", `step ${step.id}: delayMs invalid`);
    const lifetime = step.maxMs ?? 60000;
    if (!Number.isInteger(lifetime) || lifetime < 1000 || lifetime > 86400000) return bad("invalid_lifetime", `step ${step.id}: maxMs invalid`);
  }
  return { ok: true };
}

/** Argument list for an allowlisted script; built by the kernel, never supplied verbatim. */
export function scriptArgs(step, resultPort, jobId) {
  const def = SCRIPTS[step.script];
  if (def.target) return [resultPort, jobId, step.target, step.delayMs ?? 0];
  if (def.hostList) return [resultPort, jobId, step.hosts.join(",")];
  return [resultPort, jobId];
}

/** Envelope check for items read from the result port (any script can write to any port). */
export function isResultItem(item) {
  return !!item && typeof item === "object" && item.sn === 1 && typeof item.jobId === "string" && ID_PATTERN.test(item.jobId) && typeof item.kind === "string";
}

/** Owned-process check for processes reported by a probe: SynthNode file and SynthNode job tag. */
export function isOwnedProcess(p) {
  if (!p || typeof p.filename !== "string" || !Array.isArray(p.args)) return false;
  const def = Object.values(SCRIPTS).find((d) => d.file === p.filename);
  return !!def && typeof p.args[1] === "string" && /^sn-[0-9a-f]{8}-\d+$/.test(p.args[1]);
}
