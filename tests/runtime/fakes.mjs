// Simulated Bitburner `ns` and WebSocket for testing the SynthNode runtime outside the game.
// These are simulations: they model only the behaviour the runtime relies on (files, ports,
// exec/kill with RAM admission, atExit) and are not evidence of in-game behaviour.

import * as C from "../../src/runtime/synthnode/lib/crypto.js";

export class FakePort {
  constructor(capacity = 50) {
    this.items = [];
    this.capacity = capacity;
    this.waiters = [];
  }
  isEmpty() { return this.items.length === 0; }
  read() { return this.items.length ? this.items.shift() : "NULL PORT DATA"; }
  peek() { return this.items.length ? this.items[0] : "NULL PORT DATA"; }
  clear() { this.items = []; }
  write(v) {
    let evicted = null;
    if (this.items.length >= this.capacity) evicted = this.items.shift();
    this.items.push(structuredClone(v));
    this.fire();
    return evicted;
  }
  tryWrite(v) {
    if (this.items.length >= this.capacity) return false;
    this.items.push(structuredClone(v));
    this.fire();
    return true;
  }
  nextWrite() { return new Promise((r) => this.waiters.push(r)); }
  fire() { const w = this.waiters; this.waiters = []; w.forEach((r) => r()); }
}

export class FakeNS {
  constructor({ hosts = { home: 8 }, args = [] } = {}) {
    this.files = new Map();
    this.ports = new Map();
    this.hosts = Object.fromEntries(Object.entries(hosts).map(([h, ram]) => [h, { maxRam: ram, used: 0 }]));
    this.procs = new Map(); // pid -> { file, host, threads, ram, args, owner }
    this.nextPid = 100;
    this.args = args;
    this.pid = 1;
    this.logs = [];
    this.tlogs = [];
    this.exitHandlers = [];
    this.execCalls = [];
    this.killCalls = [];
    this.scriptRam = { default: 1.75 };
    this.ui = { getGameInfo: () => ({ version: "3.0.2", commit: "5b36fe2", platform: "Browser" }), openTail() {}, setTailTitle() {}, resizeTail() {} };
    this.port = { getHandle: (n) => this.handle(n) };
  }
  handle(n) {
    if (!this.ports.has(n)) this.ports.set(n, new FakePort());
    return this.ports.get(n);
  }
  disableLog() {}
  print(...a) { this.logs.push(a.join(" ")); }
  tprint(...a) { this.tlogs.push(a.join(" ")); }
  read(f) { return this.files.get(f) ?? ""; }
  write(f, data, mode) { this.files.set(f, mode === "a" ? (this.files.get(f) ?? "") + data : data); }
  asleep(ms) { return new Promise((r) => setTimeout(r, ms)); }
  atExit(fn) { this.exitHandlers.push(fn); }
  self() { return { ramUsage: 3.4, threads: 1 }; }
  /** Simulates game admission: host must exist, file must "exist", RAM must fit. */
  exec(file, host, opts, ...args) {
    const threads = typeof opts === "number" ? opts : opts.threads;
    this.execCalls.push({ file, host, threads, args, opts });
    const h = this.hosts[host];
    if (!h) return 0;
    const ram = (this.scriptRam[file] ?? this.scriptRam.default) * threads;
    if (h.used + ram > h.maxRam + 1e-9) return 0;
    h.used += ram;
    const pid = this.nextPid++;
    this.procs.set(pid, { file, host, threads, ram, args, owner: "synthnode" });
    return pid;
  }
  kill(pid) {
    this.killCalls.push(pid);
    const p = this.procs.get(pid);
    if (!p) return false;
    this.hosts[p.host].used -= p.ram;
    this.procs.delete(pid);
    return true;
  }
  /** Start an unrelated "player" process that SynthNode must never terminate. */
  startPlayerProcess(host, file, ram) {
    const pid = this.nextPid++;
    this.hosts[host].used += ram;
    this.procs.set(pid, { file, host, threads: 1, ram, args: [], owner: "player" });
    return pid;
  }
  /** Simulate a job finishing and reporting through the result port. */
  finish(pid, port, data = {}) {
    const p = this.procs.get(pid);
    if (!p) return;
    this.handle(port).tryWrite({ sn: 1, jobId: p.args[1], kind: "done", ok: true, data });
    this.kill(pid);
    this.killCalls.pop();
  }
  runExitHandlers() { for (const h of this.exitHandlers) h(); }
}

/** In-memory WebSocket pair. The kernel holds a FakeSocket; the test drives a SimDesktop. */
export class FakeSocket {
  static server = null; // set by tests: (socket) => void, or null to refuse
  constructor(url) {
    this.url = url;
    this.readyState = 0;
    this.sent = [];
    this.peer = null;
    setTimeout(() => {
      if (!FakeSocket.server) {
        this.readyState = 3;
        this.onclose && this.onclose({ code: 1006, reason: "" });
        return;
      }
      this.readyState = 1;
      this.onopen && this.onopen({});
      FakeSocket.server(this);
    }, 1);
  }
  send(text) {
    if (this.readyState !== 1) throw new Error("not open");
    this.sent.push(text);
    if (this.peer) {
      const peer = this.peer;
      peer.chain = (peer.chain || Promise.resolve()).then(() => peer.receive(text)).catch((e) => { peer.failures = (peer.failures || []).concat(String(e)); });
    }
  }
  close(code = 1000, reason = "") {
    if (this.readyState === 3) return;
    this.readyState = 3;
    if (this.peer) this.peer.closedByRuntime(code, reason);
  }
  /** Desktop side closes or the connection drops. */
  drop(code = 1006, reason = "") {
    if (this.readyState === 3) return;
    this.readyState = 3;
    setTimeout(() => this.onclose && this.onclose({ code, reason }), 0);
  }
  deliver(text) {
    if (this.readyState === 1) setTimeout(() => this.onmessage && this.onmessage({ data: text }), 0);
  }
}

/** Simulated desktop implementing protocol v1 with the shared crypto helpers. */
export class SimDesktop {
  constructor({ key, installId = "d".repeat(32), systemId = "DESK-TEST", badProof = false, mode = "normal" } = {}) {
    this.key = key; // Uint8Array or null (unknown pairing)
    this.installId = installId;
    this.systemId = systemId;
    this.badProof = badProof;
    this.mode = mode;
    this.sock = null;
    this.authed = false;
    this.inbox = [];
    this.replies = new Map();
    this.closed = [];
    this.txSeq = 0;
    this.rxSeq = 0;
    this.hellos = [];
    this.errors = [];
  }
  attach(sock) {
    this.sock = sock;
    sock.peer = this;
    this.authed = false;
    this.txSeq = 0;
    this.rxSeq = 0;
    this.connectionId = C.randomHex(12);
    this.nonce = C.bytesToB64(C.randomBytes(32));
    const minP = this.mode === "future" ? 2 : 1;
    sock.deliver(JSON.stringify({ type: "challenge", protocol: minP, minProtocol: minP, maxProtocol: minP + (this.mode === "future" ? 0 : 0), connectionId: this.connectionId, nonce: this.nonce, desktop: { installId: this.installId, systemId: this.systemId, version: "test" } }));
  }
  fields(hello) {
    return {
      connectionId: this.connectionId,
      serverNonce: this.nonce,
      clientNonce: hello.clientNonce,
      desktopInstallId: this.installId,
      gameInstallId: hello.runtime.gameInstallId,
      instanceId: hello.runtime.instanceId,
      keyId: hello.keyId,
      protocol: hello.protocol,
    };
  }
  async receive(text) {
    if (this.authed) {
      const f = JSON.parse(text);
      const mac = await C.hmacB64(this.sessionKey, C.frameMacText("r2d", f.s, f.b));
      if (mac !== f.m || f.s <= this.rxSeq) throw new Error("desktop: runtime frame integrity failure");
      this.rxSeq = f.s;
      const body = JSON.parse(f.b);
      this.inbox.push(body);
      if (body.type === "reply") this.replies.set(body.id, body);
      return;
    }
    const msg = JSON.parse(text);
    if (msg.type === "error") { this.errors.push(msg); return; }
    if (msg.type !== "hello") return;
    this.hellos.push(msg);
    if (!this.key) {
      this.sock.deliver(JSON.stringify({ type: "pairing_required", message: "enter code" }));
      return;
    }
    const k = await C.hmacKey(this.key);
    const expected = await C.hmacB64(k, C.transcript("synthnode/auth/runtime/v1", this.fields(msg)));
    if (expected !== msg.mac) {
      this.sock.deliver(JSON.stringify({ type: "auth_failed", code: "invalid_credential" }));
      setTimeout(() => this.sock.drop(4001, "auth failed"), 5);
      return;
    }
    const proof = this.badProof ? C.bytesToB64(C.randomBytes(32)) : await C.hmacB64(k, C.transcript("synthnode/auth/desktop/v1", this.fields(msg)));
    this.sessionKey = await C.hmacKey(await C.deriveSessionKey(this.key, this.fields(msg)));
    this.sock.deliver(JSON.stringify({ type: "auth_ok", proof }));
    this.authed = !this.badProof;
  }
  closedByRuntime(code, reason) {
    this.closed.push({ code, reason });
    this.authed = false;
  }
  /** Send an authenticated body; returns the frame text (for replay tests). */
  async sendBody(body, { tamper = false, seq } = {}) {
    const text = JSON.stringify(body);
    const s = seq ?? ++this.txSeq;
    let mac = await C.hmacB64(this.sessionKey, C.frameMacText("d2r", s, text));
    if (tamper) mac = C.bytesToB64(C.randomBytes(32));
    const frame = JSON.stringify({ v: 1, s, m: mac, b: text });
    this.sock.deliver(frame);
    return frame;
  }
  async waitReply(id, ms = 2000) {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      if (this.failures && this.failures.length) throw new Error(this.failures[0]);
      if (this.replies.has(id)) return this.replies.get(id);
      await new Promise((r) => setTimeout(r, 5));
    }
    throw new Error(`no reply for ${id}`);
  }
}

export async function waitFor(pred, ms = 3000, what = "condition") {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    if (await pred()) return;
    await new Promise((r) => setTimeout(r, 5));
  }
  throw new Error(`timed out waiting for ${what}`);
}

export const CONFIG = { owner: "synthnode", format: 1, url: "ws://127.0.0.1:12526/runtime", resultPort: 7601, statusPort: 7602, deploymentId: "dep1" };
