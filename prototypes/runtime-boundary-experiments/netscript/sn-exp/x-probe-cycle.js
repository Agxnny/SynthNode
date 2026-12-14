// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E: round trip of transient probes launched with exec on home and answered through a port. Args: repeats.
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const repeats = Number(ns.args[0] ?? 5); const P = 7500; const h = ns.port.getHandle(P); h.clear();
  const probes = ["p-player.js", "p-programs.js", "p-topology.js", "p-progression.js", "p-market-access.js", "p-processes.js"];
  const r = {};
  for (const probe of probes) {
    const times = []; const release = []; let aliveAtMessage = 0; let bytes = 0; let failures = 0;
    for (let i = 0; i < repeats; i++) {
      const t0 = performance.now();
      const pid = ns.exec(`sn-exp/${probe}`, "home", { temporary: true }, P, `${probe}-${i}`, "home");
      if (!pid) { failures++; continue; }
      let m = null; const end = t0 + 5000;
      while (!m && performance.now() < end) { if (!h.isEmpty()) m = h.read(); else await Promise.race([h.nextWrite(), ns.asleep(100)]); }
      times.push(performance.now() - t0);
      if (m) bytes = JSON.stringify(m).length;
      // The message can arrive before the probe has exited and released its RAM.
      const tm = performance.now(); let stillRunningAtMessage = ns.isRunning(pid);
      while (ns.isRunning(pid) && performance.now() - tm < 2000) await ns.asleep(0);
      release.push(performance.now() - tm); if (stillRunningAtMessage) aliveAtMessage++;
    }
    times.sort((a, b) => a - b);
    r[probe] = { ram: ns.getScriptRam(`sn-exp/${probe}`, "home"), roundTripMsP50: Number(times[Math.floor(times.length / 2)].toFixed(2)), maxMs: Number(times[times.length - 1].toFixed(2)), payloadChars: bytes, failures, aliveAtMessage, releaseWaitMsMax: Number(Math.max(...release).toFixed(2)) };
    if (probe === "p-progression.js") r.immediateRelaunch = await immediate(ns, h, P);
  }
  save(ns, "probe-cycle", r);
}
// Relaunch the 2.60 GB probe as soon as its message arrives, without waiting for exit (8 GB home).
async function immediate(ns, h, P) {
  const out = []; h.clear();
  for (let i = 0; i < 3; i++) {
    const pid = ns.exec("sn-exp/p-progression.js", "home", { temporary: true }, P, `imm-${i}`);
    out.push(pid);
    if (!pid) continue;
    while (h.isEmpty()) await Promise.race([h.nextWrite(), ns.asleep(100)]);
    h.read();
  }
  await ns.asleep(200);
  return out;
}
