// Simulated runtime tests: the real kernel code against a fake `ns`, an in-memory socket and a
// simulated desktop. Run: node --test tests/runtime
import { test, beforeEach } from "node:test";
import assert from "node:assert/strict";
import { FakeNS, FakeSocket, SimDesktop, waitFor, CONFIG } from "./fakes.mjs";
import { createKernel, kernelMain, loadIdentity, loadCredential, TIMING, parseFlags } from "../../src/runtime/synthnode/lib/kernel-core.js";
import { CONFIG_FILE, CREDENTIAL_FILE, IDENTITY_FILE } from "../../src/runtime/synthnode/lib/protocol.js";
import * as C from "../../src/runtime/synthnode/lib/crypto.js";

TIMING.heartbeatTimeoutMs = 400;
TIMING.loopMs = 20;
TIMING.pairingRetryMs = 50;
TIMING.authFailureRetryMs = 200;
TIMING.maxBackoffMs = 50;

const running = [];
beforeEach(() => {
  for (const k of running.splice(0)) k.state.stopReason = "test end";
  FakeSocket.server = null;
});

async function boot({ hosts = { home: 8, n00dles: 4, foodnstuff: 16 }, desktop = {}, keyOverride } = {}) {
  const ns = new FakeNS({ hosts });
  ns.files.set(CONFIG_FILE, JSON.stringify(CONFIG));
  const identity = loadIdentity(ns, "");
  const credential = await loadCredential(ns, false);
  const sim = new SimDesktop({ key: keyOverride === undefined ? credential.key : keyOverride, ...desktop });
  FakeSocket.server = (sock) => sim.attach(sock);
  const kernel = createKernel(ns, { config: { ...CONFIG }, identity, credential }, { WebSocket: FakeSocket });
  running.push(kernel);
  const done = kernel.loop();
  return { ns, sim, kernel, done, identity, credential };
}

const plan = (sim, steps, extra = {}) => ({ type: "plan", id: "plan-" + C.randomHex(4), session: sim.connectionId, expiresAt: Date.now() + 10000, steps, ...extra });

test("first start creates identity and a 256-bit credential; code is printed, key never logged", async () => {
  const ns = new FakeNS();
  ns.files.set(CONFIG_FILE, JSON.stringify(CONFIG));
  FakeSocket.server = null;
  const p = kernelMain(ns, { WebSocket: FakeSocket });
  await waitFor(() => ns.files.has(CREDENTIAL_FILE), 1000, "credential");
  const cred = JSON.parse(ns.files.get(CREDENTIAL_FILE));
  assert.equal(C.b64ToBytes(cred.key).length, 32);
  const id = JSON.parse(ns.files.get(IDENTITY_FILE));
  assert.match(id.gameInstallId, /^[0-9a-f]{32}$/);
  assert.match(id.systemId, /^GAME-[0-9A-F]{6}$/);
  const code = C.pairingCode(C.b64ToBytes(cred.key));
  assert.ok(ns.tlogs.join("\n").includes(code), "pairing code printed to terminal");
  await new Promise((r) => setTimeout(r, 100));
  assert.ok(!ns.logs.join("\n").includes(cred.key), "key not in script log");
  assert.ok(!ns.logs.join("\n").includes(code), "code not in script log");
  ns.runExitHandlers();
  ns.handle(CONFIG.statusPort).clear();
  void p;
});

test("pairing code round-trips through base32 and identifies the key", async () => {
  const key = C.randomBytes(32);
  const code = C.pairingCode(key);
  assert.equal(code.replace(/-/g, "").length, 52);
  assert.deepEqual(C.base32Decode(code.toLowerCase()), key);
  assert.equal(C.base32Decode("not*base32"), null);
});

test("mutual authentication succeeds and the session starts with automation stopped", async () => {
  const { sim, kernel } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  assert.equal(kernel.state.automation, "stopped");
  assert.equal(sim.hellos[0].runtime.version, "0.2.0");
  assert.equal(sim.hellos[0].keyId.length, 16);
});

test("commands sent before authentication are never executed", async () => {
  const ns = new FakeNS();
  ns.files.set(CONFIG_FILE, JSON.stringify(CONFIG));
  const identity = loadIdentity(ns, "");
  const credential = await loadCredential(ns, false);
  // A rogue endpoint that skips authentication and sends a plan in the clear.
  FakeSocket.server = (sock) => {
    sock.peer = { receive() {}, closedByRuntime() {} };
    sock.deliver(JSON.stringify({ type: "plan", id: "p1", session: "", expiresAt: Date.now() + 9999, steps: [{ id: "s", script: "w.hack", host: "home", threads: 1, target: "n00dles" }] }));
    sock.deliver(JSON.stringify({ type: "control", id: "c1", action: "run" }));
  };
  const kernel = createKernel(ns, { config: { ...CONFIG }, identity, credential }, { WebSocket: FakeSocket });
  running.push(kernel);
  kernel.loop();
  await new Promise((r) => setTimeout(r, 150));
  assert.equal(ns.execCalls.length, 0);
  assert.equal(kernel.state.automation, "stopped");
});

test("incorrect key is rejected and no session is established", async () => {
  const { kernel, sim, ns } = await boot({ keyOverride: C.randomBytes(32) });
  await waitFor(() => sim.hellos.length >= 2, 2000, "retries");
  assert.equal(kernel.state.authed, false);
  assert.equal(sim.authed, false);
  assert.equal(ns.execCalls.length, 0);
});

test("desktop that cannot prove the key (impostor) is rejected by the runtime", async () => {
  const { kernel, sim } = await boot({ desktop: { badProof: true } });
  await waitFor(() => sim.closed.some((c) => c.code === 4001), 2000, "runtime closes");
  assert.equal(kernel.state.authed, false);
});

test("unknown pairing: runtime waits and retries without counting failures", async () => {
  const { kernel, sim } = await boot({ keyOverride: null });
  await waitFor(() => sim.hellos.length >= 3, 2000, "pairing retries");
  assert.equal(kernel.state.authFailures, 0);
  assert.equal(kernel.state.authed, false);
  assert.ok(["pairing", "connecting", "authenticating"].includes(kernel.state.phase));
});

test("protocol mismatch stops the kernel instead of retrying", async () => {
  const { done, kernel, sim } = await boot({ desktop: { mode: "future" } });
  await done;
  await waitFor(() => sim.errors.length > 0, 1000, "error delivered");
  assert.match(kernel.state.stopReason, /protocol/);
  assert.equal(sim.errors[0].code, "protocol_unsupported");
});

test("plans: allowlist, automation state, session binding, expiry, validation", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const send = async (body) => { await sim.sendBody(body); return sim.waitReply(body.id); };
  // Workers refused while automation is stopped; probes allowed.
  let r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home", threads: 1, target: "n00dles" }]));
  assert.equal(r.status, "rejected");
  assert.equal(r.error.code, "automation_stopped");
  r = await send(plan(sim, [{ id: "a", script: "p.network", host: "home", threads: 1 }]));
  assert.equal(r.status, "ok");
  assert.equal(ns.execCalls.at(-1).file, "synthnode/p-network.js");
  assert.equal(ns.execCalls.at(-1).opts.temporary, true);
  r = await send({ type: "control", id: "c-run", action: "run" });
  assert.equal(r.data.automation, "running");
  r = await send(plan(sim, [{ id: "a", script: "ns.exec", host: "home", threads: 1 }]));
  assert.equal(r.error.code, "unsupported_script");
  r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home", threads: 1, target: "n00dles" }], { session: "other" }));
  assert.equal(r.error.code, "stale_session");
  r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home", threads: 1, target: "n00dles" }], { expiresAt: Date.now() - 1 }));
  assert.equal(r.error.code, "expired");
  r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home;rm", threads: 1, target: "n00dles" }]));
  assert.equal(r.error.code, "invalid_host");
  r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home", threads: 0, target: "n00dles" }]));
  assert.equal(r.error.code, "invalid_threads");
  r = await send(plan(sim, [{ id: "a", script: "w.hack", host: "home", threads: 1.5, target: "n00dles" }]));
  assert.equal(r.error.code, "invalid_threads");
  r = await send({ type: "eval", id: "x1", code: "ns.rm('x')" });
  assert.equal(r.error.code, "unsupported_command");
  r = await send({ type: "control", id: "c-pause", action: "pause" });
  r = await send(plan(sim, [{ id: "a", script: "w.grow", host: "home", threads: 1, target: "n00dles" }]));
  assert.equal(r.error.code, "automation_paused");
});

test("distributed launch: exec on several hosts, admission failure reported per step, args built by kernel", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  await sim.sendBody({ type: "control", id: "run", action: "run" });
  await sim.waitReply("run");
  const body = plan(sim, [
    { id: "w1", script: "w.weaken", host: "foodnstuff", threads: 8, target: "n00dles" },
    { id: "w2", script: "w.weaken", host: "n00dles", threads: 2, target: "n00dles", delayMs: 30 },
    { id: "w3", script: "w.weaken", host: "n00dles", threads: 2, target: "n00dles" }, // no RAM left
  ]);
  await sim.sendBody(body);
  const r = await sim.waitReply(body.id);
  assert.deepEqual(r.data.steps.map((s) => s.ok), [true, true, false]);
  assert.match(r.data.steps[2].error, /refused/);
  const call = ns.execCalls.find((c) => c.host === "n00dles");
  assert.deepEqual(call.args.slice(0, 1), [CONFIG.resultPort]);
  assert.match(call.args[1], /^sn-[0-9a-f]{8}-\d+$/);
  assert.deepEqual(call.args.slice(2), ["n00dles", 30]);
  assert.equal(kernel.state.jobs.size, 2);
  // A worker result is forwarded and the job is retired.
  ns.finish(r.data.steps[0].pid, CONFIG.resultPort, { op: "weaken", value: 0.4 });
  await waitFor(() => sim.inbox.some((m) => m.type === "job" && m.kind === "done"), 1000, "job result");
  assert.equal(kernel.state.jobs.size, 1);
});

test("duplicate command id returns the cached reply without executing again", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const body = plan(sim, [{ id: "p", script: "p.state", host: "home", threads: 1 }]);
  await sim.sendBody(body);
  await sim.waitReply(body.id);
  sim.replies.delete(body.id);
  await sim.sendBody(body);
  const again = await sim.waitReply(body.id);
  assert.equal(again.duplicate, true);
  assert.equal(ns.execCalls.length, 1);
});

test("tampered or replayed frames end the session and fail closed", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const frame = await sim.sendBody({ type: "control", id: "r1", action: "run" });
  await sim.waitReply("r1");
  await sim.sendBody(plan(sim, [{ id: "w", script: "w.hack", host: "home", threads: 2, target: "n00dles" }]));
  await waitFor(() => kernel.state.jobs.size === 1, 1000, "job");
  sim.sock.deliver(frame); // replay of an earlier valid frame
  await waitFor(() => !kernel.state.authed, 1000, "session closed");
  assert.equal(kernel.state.automation, "stopped");
  assert.equal(kernel.state.jobs.size, 0);
  assert.equal(kernel.state.lastShutdown.reason, "integrity failure");
  assert.equal(ns.procs.size, 0);
  // Re-authenticates on a new connection; a tampered frame on it is rejected the same way.
  await waitFor(() => kernel.state.authed && sim.authed, 3000, "re-auth");
  await sim.sendBody({ type: "control", id: "r2", action: "run" }, { tamper: true });
  await waitFor(() => !kernel.state.authed, 1000, "closed after tamper");
  assert.equal(kernel.state.automation, "stopped");
});

test("connection loss: owned jobs terminated, unrelated processes untouched, automation requires a new run", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const playerPid = ns.startPlayerProcess("home", "my-script.js", 2);
  await sim.sendBody({ type: "control", id: "run", action: "run" });
  await sim.waitReply("run");
  const body = plan(sim, [
    { id: "a", script: "w.grow", host: "foodnstuff", threads: 4, target: "n00dles" },
    { id: "b", script: "w.hack", host: "n00dles", threads: 1, target: "n00dles" },
  ]);
  await sim.sendBody(body);
  await sim.waitReply(body.id);
  assert.equal(kernel.state.jobs.size, 2);
  sim.sock.drop(1006);
  await waitFor(() => kernel.state.lastShutdown, 1000, "shutdown");
  assert.equal(kernel.state.jobs.size, 0);
  assert.equal(kernel.state.automation, "stopped");
  assert.ok(ns.procs.has(playerPid), "player process survives");
  assert.ok(!ns.killCalls.includes(playerPid));
  assert.equal(kernel.state.lastShutdown.killed, 2);
  // Reconnects automatically, but stays stopped until the desktop reconciles and sends run.
  const helloCount = sim.hellos.length;
  await waitFor(() => kernel.state.authed && sim.hellos.length > helloCount, 3000, "reconnect");
  assert.equal(kernel.state.automation, "stopped");
  assert.equal(sim.hellos.at(-1).lastShutdown.killed, 2);
  const r = plan(sim, [{ id: "c", script: "w.hack", host: "home", threads: 1, target: "n00dles" }]);
  await sim.sendBody(r);
  assert.equal((await sim.waitReply(r.id)).error.code, "automation_stopped");
});

test("silent desktop (no heartbeats) is detected within the heartbeat timeout and shuts down", async () => {
  const { sim, kernel } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  await sim.sendBody({ type: "control", id: "run", action: "run" });
  await sim.waitReply("run");
  await sim.sendBody(plan(sim, [{ id: "a", script: "w.weaken", host: "foodnstuff", threads: 2, target: "n00dles" }]));
  await waitFor(() => kernel.state.jobs.size === 1, 1000, "job");
  sim.sock.peer = { receive() {}, closedByRuntime() {} }; // desktop goes silent, socket stays open
  const t0 = Date.now();
  await waitFor(() => kernel.state.lastShutdown, 3000, "heartbeat shutdown");
  const s = kernel.state.lastShutdown;
  assert.equal(s.reason, "heartbeat timeout");
  assert.ok(s.silenceMs >= TIMING.heartbeatTimeoutMs && s.silenceMs < TIMING.heartbeatTimeoutMs + 300, `silence ${s.silenceMs}`);
  assert.ok(Date.now() - t0 < TIMING.heartbeatTimeoutMs + 400);
  assert.equal(kernel.state.jobs.size, 0);
});

test("heartbeats keep the session alive and are acknowledged", async () => {
  const { sim, kernel } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  for (let i = 0; i < 8; i++) {
    await sim.sendBody({ type: "hb", t: Date.now(), rtt: 3 });
    await new Promise((r) => setTimeout(r, 100));
  }
  assert.ok(kernel.state.authed);
  assert.ok(sim.inbox.filter((m) => m.type === "hb_ack").length >= 7);
  assert.equal(kernel.state.lastLatencyMs, 3);
});

test("stop terminates owned jobs; pause keeps them; cancel targets single jobs", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  await sim.sendBody({ type: "control", id: "run", action: "run" });
  await sim.waitReply("run");
  const body = plan(sim, [
    { id: "a", script: "w.grow", host: "foodnstuff", threads: 1, target: "n00dles" },
    { id: "b", script: "w.grow", host: "foodnstuff", threads: 1, target: "n00dles" },
    { id: "c", script: "w.grow", host: "foodnstuff", threads: 1, target: "n00dles" },
  ]);
  await sim.sendBody(body);
  const r = await sim.waitReply(body.id);
  await sim.sendBody({ type: "control", id: "pause", action: "pause" });
  await sim.waitReply("pause");
  assert.equal(kernel.state.jobs.size, 3);
  await sim.sendBody({ type: "cancel", id: "cx", jobIds: [r.data.steps[0].jobId, "sn-00000000-999"] });
  const cr = await sim.waitReply("cx");
  assert.deepEqual(cr.data.jobs.map((j) => j.killed), [true, false]);
  const playerPid = ns.startPlayerProcess("foodnstuff", "player.js", 1);
  await sim.sendBody({ type: "control", id: "stop", action: "stop" });
  const sr = await sim.waitReply("stop");
  assert.equal(sr.data.killed, 2);
  assert.equal(kernel.state.jobs.size, 0);
  assert.ok(ns.procs.has(playerPid));
});

test("reap only terminates PIDs a probe reported as SynthNode-owned", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  // Leftover worker from an earlier kernel instance, and a player process with a similar name.
  const leftover = ns.startPlayerProcess("foodnstuff", "synthnode/w-hack.js", 1.7);
  ns.procs.get(leftover).args = [7601, "sn-0badc0de-4", "n00dles", 0];
  const lookalike = ns.startPlayerProcess("foodnstuff", "synthnode/w-hack.js", 1.7);
  ns.procs.get(lookalike).args = ["n00dles"];
  const body = plan(sim, [{ id: "n", script: "p.network", host: "home", threads: 1 }]);
  await sim.sendBody(body);
  const r = await sim.waitReply(body.id);
  const probePid = r.data.steps[0].pid;
  const procs = [...ns.procs.entries()].filter(([, p]) => p.host === "foodnstuff").map(([pid, p]) => ({ pid, filename: p.file, threads: 1, args: p.args }));
  ns.finish(probePid, CONFIG.resultPort, { at: Date.now(), hosts: [{ hostname: "foodnstuff", processes: procs }] });
  await waitFor(() => kernel.state.observedOwned.size === 1, 1000, "observed");
  await sim.sendBody({ type: "reap", id: "reap1", pids: [leftover, lookalike, 1] });
  const rr = await sim.waitReply("reap1");
  assert.deepEqual(rr.data.pids.map((p) => p.killed), [true, false, false]);
  assert.ok(ns.procs.has(lookalike));
});

test("kernel termination (atExit) terminates owned jobs only", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  await sim.sendBody({ type: "control", id: "run", action: "run" });
  await sim.waitReply("run");
  const playerPid = ns.startPlayerProcess("home", "mine.js", 1);
  await sim.sendBody(plan(sim, [{ id: "a", script: "w.weaken", host: "foodnstuff", threads: 3, target: "n00dles" }]));
  await waitFor(() => kernel.state.jobs.size === 1, 1000, "job");
  ns.runExitHandlers();
  assert.equal(kernel.state.jobs.size, 0);
  assert.ok(ns.procs.has(playerPid));
  assert.equal([...ns.procs.values()].filter((p) => p.owner === "synthnode").length, 0);
});

test("results from unknown job ids and foreign port writes are ignored", async () => {
  const { sim, kernel, ns } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const h = ns.handle(CONFIG.resultPort);
  h.tryWrite("garbage");
  h.tryWrite({ sn: 1, jobId: "sn-12345678-1", kind: "done", ok: true, data: { value: 1e12 } });
  h.tryWrite({ sn: 2, jobId: "x" });
  await new Promise((r) => setTimeout(r, 100));
  assert.equal(sim.inbox.filter((m) => m.type === "job").length, 0);
});

test("status port carries identities and state for the in-game panel", async () => {
  const { sim, kernel, ns, identity } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  await new Promise((r) => setTimeout(r, 50));
  kernel.state.nextStatusAt = 0;
  await waitFor(() => ns.handle(CONFIG.statusPort).peek()?.authenticated === true, 2000, "status");
  const s = ns.handle(CONFIG.statusPort).peek();
  assert.equal(s.gameSystemId, identity.systemId);
  assert.equal(s.desktopSystemId, "DESK-TEST");
  assert.equal(s.automation, "stopped");
});

test("identity.set changes the display ID without touching the installation ID or pairing", async () => {
  const { sim, kernel, ns, identity } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const installId = identity.gameInstallId;
  await sim.sendBody({ type: "identity.set", id: "i1", systemId: "Main Save" });
  assert.equal((await sim.waitReply("i1")).data.systemId, "Main Save");
  await sim.sendBody({ type: "identity.set", id: "i2", systemId: "<script>" });
  assert.equal((await sim.waitReply("i2")).status, "rejected");
  const doc = JSON.parse(ns.files.get(IDENTITY_FILE));
  assert.equal(doc.gameInstallId, installId);
  assert.equal(doc.systemId, "Main Save");
});

test("pairing.rotate replaces the key, prints a new code and ends the session", async () => {
  const { sim, kernel, ns, credential } = await boot();
  await waitFor(() => kernel.state.authed && sim.authed, 2000, "auth");
  const oldKeyId = credential.keyId;
  await sim.sendBody({ type: "pairing.rotate", id: "rot" });
  await sim.waitReply("rot");
  await waitFor(() => !kernel.state.authed && kernel.state.phase !== "authenticated", 1000, "closed");
  const doc = JSON.parse(ns.files.get(CREDENTIAL_FILE));
  assert.notEqual(doc.keyId, oldKeyId);
  assert.ok(ns.tlogs.join("\n").includes(C.pairingCode(C.b64ToBytes(doc.key))));
  // The old key no longer authenticates.
  await new Promise((r) => setTimeout(r, 200));
  assert.equal(kernel.state.authed, false);
});

test("second kernel refuses to start while the first is alive", async () => {
  const { ns } = await boot();
  await waitFor(() => ns.handle(CONFIG.statusPort).peek()?.sn === 1, 2000, "status");
  const before = ns.tlogs.length;
  await kernelMain(ns, { WebSocket: FakeSocket });
  assert.match(ns.tlogs.slice(before).join("\n"), /already running/);
});

test("missing configuration produces a clear error and no socket", async () => {
  const ns = new FakeNS();
  await kernelMain(ns, { WebSocket: FakeSocket });
  assert.match(ns.tlogs.join("\n"), /configuration file is missing/);
});

test("flags", () => {
  assert.deepEqual(parseFlags(["--new-key", "--system-id", "Alpha"]), { newKey: true, showCode: false, systemId: "Alpha" });
});

test("--new-key rotates the credential, prints the new code and exits without connecting", async () => {
  const ns = new FakeNS();
  ns.files.set(CONFIG_FILE, JSON.stringify(CONFIG));
  const first = await loadCredential(ns, false);
  ns.args = ["--new-key"];
  let opened = 0;
  class CountingSocket extends FakeSocket { constructor(...a) { super(...a); opened++; } }
  await kernelMain(ns, { WebSocket: CountingSocket });
  const doc = JSON.parse(ns.files.get(CREDENTIAL_FILE));
  assert.notEqual(doc.keyId, first.keyId);
  assert.ok(ns.tlogs.join("\n").includes(C.pairingCode(C.b64ToBytes(doc.key))));
  assert.match(ns.tlogs.join("\n"), /run synthnode\/kernel\.js/);
  assert.equal(opened, 0);
});

test("a killed kernel marks its status as ended so a restart is not refused", async () => {
  const { ns, kernel } = await boot();
  await waitFor(() => ns.handle(CONFIG.statusPort).peek()?.sn === 1, 2000, "status");
  ns.runExitHandlers();
  kernel.state.stopReason = "killed";
  assert.equal(ns.handle(CONFIG.statusPort).peek().ended, true);
  const before = ns.tlogs.length;
  ns.args = ["--new-key"]; // a one-shot that still goes through the single-instance check
  await kernelMain(ns, { WebSocket: FakeSocket });
  assert.doesNotMatch(ns.tlogs.slice(before).join("\n"), /already running/);
  assert.match(ns.tlogs.slice(before).join("\n"), /new pairing key was generated/);
});
