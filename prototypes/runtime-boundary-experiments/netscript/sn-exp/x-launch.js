// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E2/E8: exec-only dispatch benchmark. Launches N reporting workers across rooted hosts (home last), measures exec
// call time, admission failures, start latency and message delivery through one port.
// Args: label, N, mode ("write"|"try"), drainDelayMs, messagesPerWorker(unused, 1), holdMs
import { save, rootedHosts } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const [label, n, mode, drainDelayMs, , holdMs] = ns.args;
  const PORT = 7200; const h = ns.port.getHandle(PORT); h.clear();
  const hosts = rootedHosts(ns).filter((x) => x !== "home").concat(["home"]);
  const free = (x) => ns.getServerMaxRam(x) - ns.getServerUsedRam(x);
  const execMs = []; let launched = 0; let firstFailure = null; const perHost = {};
  const t0 = performance.now();
  let hi = 0;
  for (let i = 0; i < n; i++) {
    while (hi < hosts.length && free(hosts[hi]) < 1.6) hi++;
    const host = hosts[Math.min(hi, hosts.length - 1)];
    const a = performance.now();
    const pid = ns.exec("sn-exp/w-report.js", host, { temporary: true }, PORT, i, a, mode, Number(holdMs ?? 0));
    execMs.push(performance.now() - a);
    if (pid) { launched++; perHost[host] = (perHost[host] || 0) + 1; } else if (firstFailure === null) firstFailure = { index: i, host, free: free(host) };
  }
  const launchDone = performance.now();
  if (drainDelayMs > 0) await ns.asleep(drainDelayMs);
  const received = new Map(); const latency = []; let polls = 0;
  const deadline = performance.now() + 15000;
  while (received.size < launched && performance.now() < deadline) {
    while (!h.isEmpty()) { const m = h.read(); if (m && m.kind === "w" && !received.has(m.job)) { received.set(m.job, m); latency.push(m.startedAt - m.launchedAt); } }
    if (received.size >= launched) break;
    polls++;
    await Promise.race([h.nextWrite(), ns.asleep(50)]);
  }
  const t1 = performance.now();
  latency.sort((x, y) => x - y);
  execMs.sort((x, y) => x - y);
  const q = (arr, p) => (arr.length ? Number(arr[Math.min(arr.length - 1, Math.floor(p * arr.length))].toFixed(3)) : null);
  save(ns, "launch-" + label, { n, mode, drainDelayMs, launched, firstFailure, perHost, received: received.size, lost: launched - received.size,
    execMs: { p50: q(execMs, 0.5), p95: q(execMs, 0.95), max: q(execMs, 1), total: Number((launchDone - t0).toFixed(2)) },
    startLatencyMs: { p50: q(latency, 0.5), p95: q(latency, 0.95), max: q(latency, 1) }, endToEndMs: Number((t1 - t0).toFixed(1)), polls });
}
