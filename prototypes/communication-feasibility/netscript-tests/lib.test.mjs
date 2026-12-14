// Automated tests for the Netscript runtime core (synthnode-proto/lib.js), run in Node.js with a
// fake `ns` object and a fake WebSocket that plays the desktop side. These are SIMULATED tests:
// they exercise the runtime's logic, not Bitburner itself.
//   node --test prototypes/communication-feasibility/netscript-tests/
import { test } from "node:test";
import assert from "node:assert/strict";
import { createHmac, randomBytes } from "node:crypto";
import {
  authTranscript, hmacB64, parsePairing, safeEqual, validateCommand, runtimeMain, PROTOCOL_VERSION,
} from "../netscript/synthnode-proto/lib.js";

const KEY = randomBytes(32);
const PAIRING = JSON.stringify({ owner: "synthnode-proto", url: "ws://127.0.0.1:12526/runtime", key: KEY.toString("base64"), resultPort: 7321, deploymentId: "dep1" });

// ---------------------------------------------------------------------------------------------
// Pure functions
// ---------------------------------------------------------------------------------------------

test("interop vector matches the C# implementation", async () => {
  const key = Uint8Array.from({ length: 32 }, (_, i) => i);
  const t = authTranscript("SNPROTO-AUTH-V1", "conn", "c2VydmVy", "Y2xpZW50", "inst", 1);
  assert.equal(t, "SNPROTO-AUTH-V1\nconn\nc2VydmVy\nY2xpZW50\ninst\n1");
  // Same constant as InteropVector.ClientMac in AuthenticationTests.cs.
  assert.equal(await hmacB64(key, t), "Kyf3q4utKNC5PHbn5URFpEDag9i453AkmIzmJ/t7jeg=");
});

test("parsePairing accepts a valid loopback pairing document", () => {
  const p = parsePairing(PAIRING);
  assert.equal(p.error, undefined);
  assert.equal(p.resultPort, 7321);
  assert.equal(p.key.length, 32);
});

test("parsePairing rejects bad documents", () => {
  const base = JSON.parse(PAIRING);
  const bad = [
    "not json",
    JSON.stringify({ ...base, owner: "someone" }),
    JSON.stringify({ ...base, url: "ws://192.168.1.5:12526/runtime" }),
    JSON.stringify({ ...base, url: "wss://example.com/runtime" }),
    JSON.stringify({ ...base, key: Buffer.alloc(8).toString("base64") }),
    JSON.stringify({ ...base, resultPort: 0 }),
  ];
  for (const b of bad) assert.ok(parsePairing(b).error, b);
});

test("validateCommand enforces the allowlist, ids, expiry and argument limits", () => {
  const now = 1000;
  const ok = (m) => validateCommand({ id: "abc", expiresAt: 2000, args: {}, ...m }, now);
  assert.equal(ok({ name: "ping" }).ok, true);
  assert.equal(ok({ name: "eval" }).code, "unsupported_command");
  assert.equal(ok({ name: "ns.hack" }).code, "unsupported_command");
  assert.equal(ok({ name: "ping", id: "bad id!" }).code, "invalid_id");
  assert.equal(ok({ name: "ping", id: "x".repeat(65) }).code, "invalid_id");
  assert.equal(ok({ name: "ping", expiresAt: 999 }).code, "expired");
  assert.equal(ok({ name: "ping", expiresAt: undefined }).code, "expired");
  assert.equal(ok({ name: "ping", args: [] }).code, "invalid_args");
  assert.equal(ok({ name: "log.write", args: { text: "" } }).code, "invalid_args");
  assert.equal(ok({ name: "log.write", args: { text: "a".repeat(201) } }).code, "invalid_args");
  assert.equal(ok({ name: "log.write", args: { text: "line\nbreak" } }).code, "invalid_args");
  assert.equal(ok({ name: "log.write", args: { text: "a".repeat(200) } }).ok, true);
  assert.equal(ok({ name: "worker.start", args: { n: 0 } }).code, "invalid_args");
  assert.equal(ok({ name: "worker.start", args: { n: 1.5 } }).code, "invalid_args");
  assert.equal(ok({ name: "worker.start", args: { n: 10, delayMs: 60001 } }).code, "invalid_args");
  assert.equal(ok({ name: "worker.start", args: { n: 10000000, delayMs: 0 } }).ok, true);
});

test("safeEqual", () => {
  assert.equal(safeEqual("abc", "abc"), true);
  assert.equal(safeEqual("abc", "abd"), false);
  assert.equal(safeEqual("abc", "ab"), false);
  assert.equal(safeEqual(undefined, "a"), false);
});

// ---------------------------------------------------------------------------------------------
// Runtime behaviour against a simulated desktop
// ---------------------------------------------------------------------------------------------

const mac = (label, c, clientNonce, instanceId, key = KEY) =>
  createHmac("sha256", key).update([label, c.connectionId, c.nonce, clientNonce, instanceId, "1"].join("\n")).digest("base64");

/** Simulated desktop. Each `new WebSocket()` from the runtime becomes one connection here. */
class Desktop {
  constructor({ key = KEY, protocol = PROTOCOL_VERSION, badProof = false } = {}) {
    Object.assign(this, { key, protocol, badProof, connections: [], received: [] });
    const desktop = this;
    this.Socket = class {
      constructor(url) {
        this.url = url;
        this.readyState = 0;
        this.sent = [];
        desktop.connections.push(this);
        setTimeout(() => {
          this.readyState = 1;
          this.onopen?.();
          this.challenge = { type: "challenge", protocol: desktop.protocol, connectionId: `c${desktop.connections.length}`, nonce: randomBytes(32).toString("base64") };
          this.deliver(this.challenge);
        }, 5);
      }
      deliver(obj) { setTimeout(() => this.onmessage?.({ data: JSON.stringify(obj) }), 1); }
      send(text) {
        const m = JSON.parse(text);
        this.sent.push(m);
        desktop.received.push(m);
        if (m.type === "hello") {
          const expected = mac("SNPROTO-AUTH-V1", this.challenge, m.clientNonce, m.runtime.instanceId, desktop.key);
          if (expected !== m.mac) {
            this.deliver({ type: "auth_failed", reason: "authentication failed" });
            setTimeout(() => this.remoteClose(4001, "authentication failed"), 3);
            return;
          }
          const proof = desktop.badProof ? randomBytes(32).toString("base64") : mac("SNPROTO-SRV-V1", this.challenge, m.clientNonce, m.runtime.instanceId, desktop.key);
          this.deliver({ type: "auth_ok", serverProof: proof });
        }
      }
      close() { this.readyState = 3; }
      remoteClose(code, reason) {
        if (this.readyState === 3) return;
        this.readyState = 3;
        this.onclose?.({ code, reason });
      }
    };
  }
  get last() { return this.connections.at(-1); }
  results(id) { return this.received.filter((m) => m.type === "result" && m.id === id); }
}

function fakeNs({ portData = [] } = {}) {
  const ports = new Map();
  const waiters = new Map();
  const ns = {
    pid: 42, logs: [], terminal: [], runs: [], killed: false, exitHandlers: [],
    read: (f) => (f === "synthnode-proto/pairing.txt" ? PAIRING : ""),
    disableLog() {}, print: (s) => ns.logs.push(s), tprint: (s) => ns.terminal.push(s),
    getScriptName: () => "synthnode-proto/runtime-test.js",
    atExit: (fn) => ns.exitHandlers.push(fn),
    ui: { getGameInfo: () => ({ version: "3.0.2", versionNumber: 0, commit: "test", platform: "Browser" }) },
    asleep: (ms) => new Promise((r) => setTimeout(r, Math.min(ms, 20))),
    run(script, threads, port, jobId, n) {
      ns.runs.push(script);
      if (ns.ramExhausted) return 0;
      setTimeout(() => write(port, JSON.stringify({ kind: "worker", jobId, ok: true, total: (n * (n + 1)) / 2, elapsedMs: 1 })), 5);
      return 100 + ns.runs.length;
    },
    port: {
      getHandle: (p) => ({
        isEmpty: () => !(ports.get(p) || []).length,
        read: () => ((ports.get(p) || []).shift() ?? "NULL PORT DATA"),
        nextWrite: () => new Promise((r) => (waiters.get(p) || waiters.set(p, []).get(p)).push(r)),
      }),
    },
  };
  function write(p, v) {
    (ports.get(p) || ports.set(p, []).get(p)).push(v);
    for (const r of waiters.get(p) || []) r();
    waiters.set(p, []);
  }
  for (const d of portData) write(7321, d);
  return ns;
}

async function until(cond, ms = 3000) {
  const end = Date.now() + ms;
  while (!cond()) {
    if (Date.now() > end) throw new Error("condition not met in time");
    await new Promise((r) => setTimeout(r, 5));
  }
}

/** Start the runtime; returns a stop() that simulates the script being killed. */
function start(desktop, ns, telemetry = (ctx, id) => ctx.deliverTelemetry(id, { money: 1 })) {
  globalThis.WebSocket = desktop.Socket;
  const done = runtimeMain(ns, { configuration: "T", startTelemetry: telemetry });
  return {
    done,
    stop: async () => {
      for (const fn of ns.exitHandlers) fn();
      await done;
    },
  };
}

const cmd = (sock, name, args = {}, id = `id${Math.random().toString(36).slice(2, 10)}`) => {
  sock.deliver({ type: "cmd", id, name, args, expiresAt: Date.now() + 5000 });
  return id;
};

test("runtime authenticates with HMAC and verifies the desktop's proof before accepting commands", async () => {
  const d = new Desktop();
  const ns = fakeNs();
  const rt = start(d, ns);
  await until(() => d.received.some((m) => m.type === "hello"));
  const hello = d.received.find((m) => m.type === "hello");
  assert.equal(hello.protocol, 1);
  assert.equal(hello.game.version, "3.0.2");
  assert.equal(hello.deploymentId, "dep1");
  assert.ok(!JSON.stringify(hello).includes(KEY.toString("base64")), "key must never be sent");
  await until(() => d.received.some((m) => m.type === "telemetry"));
  const id = cmd(d.last, "ping");
  await until(() => d.results(id).length === 1);
  assert.equal(d.results(id)[0].status, "ok");
  await rt.stop();
});

test("runtime ignores commands when the desktop cannot prove the key", { timeout: 15000 }, async () => {
  const d = new Desktop({ badProof: true });
  const ns = fakeNs();
  const rt = start(d, ns);
  await until(() => d.received.some((m) => m.type === "hello"));
  const first = d.last;
  const id = cmd(first, "log.write", { text: "should not run" });
  await new Promise((r) => setTimeout(r, 100));
  assert.equal(d.results(id).length, 0);
  assert.ok(!ns.logs.some((l) => l.includes("should not run")));
  assert.ok(ns.logs.some((l) => l.includes("failed to prove possession")));
  await rt.done; // gives up after three impostor desktops rather than looping
  assert.equal(d.connections.length, 3);
});

test("commands: rejection, failure, duplicates and worker correlation", async () => {
  const d = new Desktop();
  const ns = fakeNs();
  const rt = start(d, ns);
  await until(() => d.received.some((m) => m.type === "telemetry"));
  const s = d.last;

  const unsupported = cmd(s, "exec", { script: "x.js" });
  const worker = cmd(s, "worker.start", { n: 10 });
  const logId = cmd(s, "log.write", { text: "hello" });
  await until(() => d.results(unsupported).length && d.results(worker).length && d.results(logId).length);
  assert.equal(d.results(unsupported)[0].error.code, "unsupported_command");
  assert.equal(d.results(worker)[0].data.total, 55);

  // Duplicate delivery of the same id: cached result, no second execution.
  cmd(s, "log.write", { text: "hello" }, logId);
  await until(() => d.results(logId).length === 2);
  assert.equal(d.results(logId)[1].duplicate, true);
  assert.equal(ns.logs.filter((l) => l.includes("[SynthNode prototype] hello")).length, 1);

  // Insufficient RAM: launch fails and is reported as failed, runtime keeps running.
  ns.ramExhausted = true;
  const noRam = cmd(s, "worker.start", { n: 5 });
  await until(() => d.results(noRam).length === 1);
  assert.equal(d.results(noRam)[0].status, "failed");
  assert.equal(d.results(noRam)[0].error.code, "launch_failed");

  // Malformed input gets an error reply, not a crash.
  s.onmessage({ data: "{not json" });
  await until(() => d.received.some((m) => m.type === "error" && m.code === "malformed"));
  await rt.stop();
});

test("runtime reconnects with backoff after an unexpected close", async () => {
  const d = new Desktop();
  const ns = fakeNs();
  const rt = start(d, ns);
  await until(() => d.received.some((m) => m.type === "telemetry"));
  d.last.remoteClose(1006, "");
  await until(() => d.connections.length === 2, 3000);
  await until(() => d.connections[1].sent.some((m) => m.type === "hello"));
  assert.ok(ns.logs.some((l) => l.includes("reconnect attempt 1")));
  await rt.stop();
});

test("runtime stops after repeated authentication failures instead of looping", { timeout: 15000 }, async () => {
  const d = new Desktop({ key: randomBytes(32) }); // desktop has a different key
  const ns = fakeNs();
  const rt = start(d, ns);
  await rt.done;
  assert.equal(d.connections.length, 3);
  assert.ok(ns.terminal.some((l) => l.includes("re-pair required")));
});

test("runtime stops on protocol mismatch", async () => {
  const d = new Desktop({ protocol: 99 });
  const ns = fakeNs();
  const rt = start(d, ns);
  await rt.done;
  assert.ok(d.received.some((m) => m.type === "error" && m.code === "protocol_unsupported"));
  assert.ok(ns.terminal.some((l) => l.includes("protocol")));
  assert.equal(d.connections.length, 1);
});

test("a killed runtime does not open new connections", async () => {
  const d = new Desktop();
  const ns = fakeNs();
  const rt = start(d, ns);
  await until(() => d.received.some((m) => m.type === "telemetry"));
  await rt.stop();
  const count = d.connections.length;
  await new Promise((r) => setTimeout(r, 100));
  assert.equal(d.connections.length, count);
});
