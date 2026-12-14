// synthnode-proto:owned — SynthNode communication feasibility prototype. Not production code.
//
// Shared runtime core for Configuration A (runtime-a.js) and Configuration B (runtime-b.js).
//
// RAM NOTE: Bitburner's static RAM calculator charges for every identifier in reachable code whose
// name matches a Netscript function, whether or not it is called on `ns`. Do not introduce local
// identifiers named like Netscript functions (for example connect, exec, kill, scan, share, ls, ps,
// rm, cat, probe, attempt). The only chargeable Netscript call in this module is `ns.run`
// (worker/agent launch), which both configurations need.

export const PROTOCOL_VERSION = 1;
export const RUNTIME_NAME = "synthnode-proto-runtime";
export const RUNTIME_VERSION = "0.1.0";
export const PAIRING_FILE = "synthnode-proto/pairing.txt";
export const WORKER_SCRIPT = "synthnode-proto/worker.js";
export const MAX_MESSAGE_CHARS = 16384;

const HEARTBEAT_TIMEOUT_MS = 15000;
const TELEMETRY_INTERVAL_MS = 5000;
const MAX_BACKOFF_MS = 30000;
const MAX_RECONNECT_ATTEMPTS = 60;
const MAX_AUTH_FAILURES = 3;
const RESULT_CACHE_SIZE = 256;
const LOG_TEXT_MAX = 200;
const ID_PATTERN = /^[A-Za-z0-9_-]{1,64}$/;
const NULL_PORT_DATA = "NULL PORT DATA";

const COMMANDS = ["ping", "telemetry.now", "log.write", "worker.start"];

// ---------------------------------------------------------------------------------------------
// Encoding and cryptography helpers (Web Crypto; no custom primitives)
// ---------------------------------------------------------------------------------------------

export function bytesToB64(bytes) {
  let s = "";
  for (let i = 0; i < bytes.length; i++) s += String.fromCharCode(bytes[i]);
  return btoa(s);
}

export function b64ToBytes(text) {
  const s = atob(text);
  const out = new Uint8Array(s.length);
  for (let i = 0; i < s.length; i++) out[i] = s.charCodeAt(i);
  return out;
}

export function randomBytes(count) {
  const out = new Uint8Array(count);
  crypto.getRandomValues(out);
  return out;
}

export function randomHex(count) {
  return Array.from(randomBytes(count), (b) => b.toString(16).padStart(2, "0")).join("");
}

/** Canonical authentication transcript. Must match the desktop implementation exactly. */
export function authTranscript(label, connectionId, serverNonce, clientNonce, instanceId, protocol) {
  return [label, connectionId, serverNonce, clientNonce, instanceId, String(protocol)].join("\n");
}

export async function hmacB64(keyBytes, text) {
  const key = await crypto.subtle.importKey("raw", keyBytes, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const mac = await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(text));
  return bytesToB64(new Uint8Array(mac));
}

/** Constant-time comparison of two base64 strings. */
export function safeEqual(a, b) {
  if (typeof a !== "string" || typeof b !== "string" || a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

// ---------------------------------------------------------------------------------------------
// Pairing configuration
// ---------------------------------------------------------------------------------------------

/** Validate the pairing document written by the desktop through the Remote API. */
export function parsePairing(text) {
  let doc;
  try {
    doc = JSON.parse(text);
  } catch {
    return { error: "pairing file is not valid JSON" };
  }
  if (!doc || doc.owner !== "synthnode-proto") return { error: "pairing file is not owned by synthnode-proto" };
  if (typeof doc.url !== "string" || !/^ws:\/\/(127\.0\.0\.1|localhost|\[::1\]):\d{1,5}\/runtime$/.test(doc.url)) {
    return { error: "pairing url must be a loopback ws:// endpoint ending in /runtime" };
  }
  if (typeof doc.key !== "string") return { error: "pairing key missing" };
  let key;
  try {
    key = b64ToBytes(doc.key);
  } catch {
    return { error: "pairing key is not base64" };
  }
  if (key.length < 32) return { error: "pairing key too short" };
  const port = Number(doc.resultPort);
  if (!Number.isInteger(port) || port < 1) return { error: "resultPort invalid" };
  const deploymentId = typeof doc.deploymentId === "string" ? doc.deploymentId : "";
  return { url: doc.url, key, resultPort: port, deploymentId };
}

// ---------------------------------------------------------------------------------------------
// Command validation (pure; unit-testable outside the game)
// ---------------------------------------------------------------------------------------------

/** Returns { ok: true } or { ok: false, code, message }. */
export function validateCommand(msg, nowMs) {
  if (!msg || typeof msg.id !== "string" || !ID_PATTERN.test(msg.id)) {
    return { ok: false, code: "invalid_id", message: "command id missing or malformed" };
  }
  if (typeof msg.name !== "string" || !COMMANDS.includes(msg.name)) {
    return { ok: false, code: "unsupported_command", message: "command is not in the allowlist" };
  }
  if (msg.args !== undefined && (typeof msg.args !== "object" || msg.args === null || Array.isArray(msg.args))) {
    return { ok: false, code: "invalid_args", message: "args must be an object" };
  }
  if (typeof msg.expiresAt !== "number" || msg.expiresAt < nowMs) {
    return { ok: false, code: "expired", message: "command expired or has no expiry" };
  }
  const args = msg.args || {};
  if (msg.name === "log.write") {
    if (typeof args.text !== "string" || args.text.length < 1 || args.text.length > LOG_TEXT_MAX) {
      return { ok: false, code: "invalid_args", message: `text must be 1-${LOG_TEXT_MAX} characters` };
    }
    // eslint-disable-next-line no-control-regex
    if (/[\u0000-\u001f\u007f]/.test(args.text)) {
      return { ok: false, code: "invalid_args", message: "text must not contain control characters" };
    }
  }
  if (msg.name === "worker.start") {
    if (!Number.isInteger(args.n) || args.n < 1 || args.n > 10000000) {
      return { ok: false, code: "invalid_args", message: "n must be an integer 1-10000000" };
    }
    const d = args.delayMs ?? 0;
    if (!Number.isInteger(d) || d < 0 || d > 60000) {
      return { ok: false, code: "invalid_args", message: "delayMs must be an integer 0-60000" };
    }
  }
  return { ok: true };
}

// ---------------------------------------------------------------------------------------------
// Runtime
// ---------------------------------------------------------------------------------------------

/**
 * Run the communication runtime.
 *
 * @param {NS} ns
 * @param {object} cfg
 * @param {"A"|"B"} cfg.configuration
 * @param {(ctx: object) => void} cfg.startTelemetry - Begin a telemetry collection. Must eventually call
 *        ctx.deliverTelemetry(requestId, data) or ctx.failTelemetry(requestId, message).
 * @param {(ctx: object, item: object) => boolean} [cfg.handlePortItem] - Optional handler for agent output.
 */
export async function runtimeMain(ns, cfg) {
  ns.disableLog("ALL");
  const startedAt = Date.now();
  const instanceId = randomHex(16);
  const pairingText = ns.read(PAIRING_FILE);
  const pairing = parsePairing(pairingText);
  if (pairing.error) {
    ns.tprint(`ERROR SynthNode prototype runtime: ${pairing.error}. Deploy from the desktop prototype first.`);
    return;
  }
  if (!globalThis.crypto || !crypto.subtle) {
    ns.tprint("ERROR SynthNode prototype runtime: Web Crypto (crypto.subtle) is unavailable in this environment.");
    return;
  }
  const gameInfo = ns.ui.getGameInfo();
  const identity = {
    name: RUNTIME_NAME,
    version: RUNTIME_VERSION,
    configuration: cfg.configuration,
    instanceId,
    pid: ns.pid,
    host: "home",
    script: ns.getScriptName(),
  };

  const st = {
    sock: null,
    authed: false,
    serverVerified: false,
    connectionId: "",
    lastRx: 0,
    queue: [],
    wake: null,
    nextOpenAt: 0,
    attempts: 0,
    authFailures: 0,
    stopReason: "",
    telemetrySeq: 0,
    nextTelemetryAt: 0,
    telemetryInFlight: new Map(), // requestId -> { commandId|null, startedAt }
    results: new Map(), // commandId -> cached result (LRU by insertion)
    inFlight: new Set(), // commandIds currently executing
    workers: new Map(), // jobId -> { commandId, deadline }
  };

  const say = (text) => ns.print(`${new Date().toISOString()} ${text}`);

  const notify = () => {
    if (st.wake) {
      const w = st.wake;
      st.wake = null;
      w();
    }
  };

  const transmit = (obj) => {
    if (!st.sock || st.sock.readyState !== 1) return false;
    const text = JSON.stringify(obj);
    if (text.length > MAX_MESSAGE_CHARS) {
      say(`dropped oversized outbound ${obj.type}`);
      return false;
    }
    st.sock.send(text);
    return true;
  };

  const closeSocket = (code, reason) => {
    const s = st.sock;
    st.sock = null;
    st.authed = false;
    st.serverVerified = false;
    if (s) {
      s.onopen = s.onmessage = s.onclose = s.onerror = null;
      try {
        s.close(code, reason);
      } catch {
        /* already closed */
      }
    }
  };

  const scheduleReconnect = (why) => {
    st.attempts += 1;
    if (st.attempts > MAX_RECONNECT_ATTEMPTS) {
      st.stopReason = `giving up after ${MAX_RECONNECT_ATTEMPTS} reconnect attempts`;
      return;
    }
    const base = Math.min(MAX_BACKOFF_MS, 1000 * 2 ** Math.min(st.attempts - 1, 5));
    const delay = Math.round(base * (0.5 + Math.random() * 0.5));
    st.nextOpenAt = Date.now() + delay;
    say(`connection lost (${why}); reconnect attempt ${st.attempts} in ${delay} ms`);
  };

  const openSocket = () => {
    if (st.stopReason) return; // never open a socket after the script was asked to stop
    let s;
    try {
      s = new WebSocket(pairing.url);
    } catch (e) {
      scheduleReconnect(`open failed: ${e}`);
      return;
    }
    st.sock = s;
    st.lastRx = Date.now();
    s.onopen = () => {
      st.queue.push({ kind: "open" });
      notify();
    };
    s.onmessage = (ev) => {
      st.queue.push({ kind: "msg", data: ev.data });
      notify();
    };
    s.onclose = (ev) => {
      st.queue.push({ kind: "closed", code: ev.code, reason: ev.reason, sock: s });
      notify();
    };
    s.onerror = () => {
      /* close follows */
    };
  };

  const rememberResult = (result) => {
    st.results.set(result.id, result);
    while (st.results.size > RESULT_CACHE_SIZE) st.results.delete(st.results.keys().next().value);
  };

  const finishCommand = (id, status, payload) => {
    st.inFlight.delete(id);
    const result = { type: "result", id, status, at: Date.now() };
    if (status === "ok") result.data = payload;
    else result.error = payload;
    rememberResult(result);
    transmit(result);
  };

  // Context passed to configuration-specific telemetry implementations.
  const ctx = {
    ns,
    identity,
    startedAt,
    resultPort: pairing.resultPort,
    deliverTelemetry(requestId, data) {
      const entry = st.telemetryInFlight.get(requestId);
      st.telemetryInFlight.delete(requestId);
      const payload = {
        ...data,
        runtimeInstanceId: instanceId,
        runtimeUptimeMs: Date.now() - startedAt,
        configuration: cfg.configuration,
        collectionMs: entry ? Date.now() - entry.startedAt : null,
      };
      st.telemetrySeq += 1;
      transmit({ type: "telemetry", seq: st.telemetrySeq, at: Date.now(), data: payload });
      if (entry && entry.commandId) finishCommand(entry.commandId, "ok", { telemetrySeq: st.telemetrySeq });
    },
    failTelemetry(requestId, message) {
      const entry = st.telemetryInFlight.get(requestId);
      st.telemetryInFlight.delete(requestId);
      say(`telemetry failed: ${message}`);
      if (entry && entry.commandId) finishCommand(entry.commandId, "failed", { code: "telemetry_failed", message });
    },
  };

  const beginTelemetry = (commandId) => {
    const requestId = randomHex(8);
    st.telemetryInFlight.set(requestId, { commandId, startedAt: Date.now() });
    try {
      cfg.startTelemetry(ctx, requestId);
    } catch (e) {
      ctx.failTelemetry(requestId, String(e));
    }
  };

  const handleCommand = (msg) => {
    if (!st.authed) return; // never act before mutual authentication
    if (typeof msg.id === "string" && st.results.has(msg.id)) {
      transmit({ ...st.results.get(msg.id), duplicate: true });
      return;
    }
    if (typeof msg.id === "string" && st.inFlight.has(msg.id)) {
      transmit({ type: "result", id: msg.id, status: "rejected", duplicate: true, error: { code: "duplicate_in_flight", message: "command already executing" } });
      return;
    }
    const v = validateCommand(msg, Date.now());
    if (!v.ok) {
      if (typeof msg.id === "string" && ID_PATTERN.test(msg.id)) finishCommand(msg.id, "rejected", { code: v.code, message: v.message });
      else transmit({ type: "error", code: v.code, message: v.message });
      return;
    }
    st.inFlight.add(msg.id);
    const args = msg.args || {};
    switch (msg.name) {
      case "ping":
        finishCommand(msg.id, "ok", { pong: true, runtimeTime: Date.now(), instanceId });
        break;
      case "telemetry.now":
        beginTelemetry(msg.id);
        break;
      case "log.write":
        ns.print(`[SynthNode prototype] ${args.text}`);
        finishCommand(msg.id, "ok", { logged: true });
        break;
      case "worker.start": {
        const jobId = randomHex(8);
        const delayMs = args.delayMs ?? 0;
        const pid = ns.run(WORKER_SCRIPT, 1, pairing.resultPort, jobId, args.n, delayMs);
        if (!pid) {
          finishCommand(msg.id, "failed", { code: "launch_failed", message: "worker could not be started (insufficient RAM or missing script)" });
        } else {
          st.workers.set(jobId, { commandId: msg.id, pid, deadline: Date.now() + delayMs + 30000 });
        }
        break;
      }
    }
  };

  const handleText = async (text) => {
    if (typeof text !== "string" || text.length > MAX_MESSAGE_CHARS) {
      transmit({ type: "error", code: "message_too_large", message: "message rejected" });
      return;
    }
    let msg;
    try {
      msg = JSON.parse(text);
    } catch {
      transmit({ type: "error", code: "malformed", message: "invalid JSON" });
      return;
    }
    if (!msg || typeof msg.type !== "string") {
      transmit({ type: "error", code: "malformed", message: "missing type" });
      return;
    }
    switch (msg.type) {
      case "challenge": {
        if (msg.protocol !== PROTOCOL_VERSION) {
          st.stopReason = `desktop speaks protocol ${msg.protocol}, runtime speaks ${PROTOCOL_VERSION}`;
          transmit({ type: "error", code: "protocol_unsupported", message: st.stopReason });
          return;
        }
        if (typeof msg.connectionId !== "string" || typeof msg.nonce !== "string") return;
        st.connectionId = msg.connectionId;
        st.serverNonce = msg.nonce;
        st.clientNonce = bytesToB64(randomBytes(32));
        const mac = await hmacB64(
          pairing.key,
          authTranscript("SNPROTO-AUTH-V1", msg.connectionId, msg.nonce, st.clientNonce, instanceId, PROTOCOL_VERSION),
        );
        transmit({
          type: "hello",
          protocol: PROTOCOL_VERSION,
          minProtocol: PROTOCOL_VERSION,
          maxProtocol: PROTOCOL_VERSION,
          runtime: identity,
          game: gameInfo,
          deploymentId: pairing.deploymentId,
          clientNonce: st.clientNonce,
          mac,
        });
        return;
      }
      case "auth_ok": {
        const expected = await hmacB64(
          pairing.key,
          authTranscript("SNPROTO-SRV-V1", st.connectionId, st.serverNonce, st.clientNonce, instanceId, PROTOCOL_VERSION),
        );
        if (!safeEqual(expected, msg.serverProof)) {
          say("desktop failed to prove possession of the pairing key; disconnecting");
          st.authFailures += 1;
          closeSocket(4001, "server proof invalid");
          if (st.authFailures >= MAX_AUTH_FAILURES) st.stopReason = "desktop failed authentication repeatedly; re-pair required";
          else scheduleReconnect("server proof invalid");
          return;
        }
        st.authed = true;
        st.serverVerified = true;
        st.attempts = 0;
        st.authFailures = 0;
        st.nextTelemetryAt = 0;
        say(`authenticated (connection ${st.connectionId})`);
        return;
      }
      case "auth_failed":
        st.authFailures += 1;
        say(`authentication rejected by desktop (${msg.reason || "no reason"})`);
        if (st.authFailures >= MAX_AUTH_FAILURES) st.stopReason = "authentication rejected repeatedly; re-pair required";
        return;
      case "hb":
        transmit({ type: "hb_ack", seq: msg.seq, at: Date.now() });
        return;
      case "cmd":
        handleCommand(msg);
        return;
      case "error":
        say(`desktop reported error ${msg.code}: ${msg.message}`);
        if (msg.code === "protocol_unsupported") st.stopReason = "protocol version mismatch reported by desktop";
        return;
      default:
        transmit({ type: "error", code: "unknown_type", message: "unsupported message type" });
    }
  };

  const drainPort = () => {
    const handle = ns.port.getHandle(pairing.resultPort);
    for (let i = 0; i < 64 && !handle.isEmpty(); i++) {
      const raw = handle.read();
      if (raw === NULL_PORT_DATA) break;
      let item;
      try {
        item = typeof raw === "string" ? JSON.parse(raw) : raw;
      } catch {
        continue;
      }
      if (!item || typeof item.kind !== "string") continue;
      if (item.kind === "worker") {
        const w = st.workers.get(item.jobId);
        if (!w) continue;
        st.workers.delete(item.jobId);
        finishCommand(w.commandId, item.ok ? "ok" : "failed", item.ok ? { jobId: item.jobId, pid: w.pid, total: item.total, elapsedMs: item.elapsedMs } : { code: "worker_failed", message: String(item.message) });
      } else if (cfg.handlePortItem) {
        cfg.handlePortItem(ctx, item);
      }
    }
  };

  // atExit runs when the script is killed. Mark the runtime stopped first so that the main loop,
  // which may still be scheduled once more, cannot open a fresh socket from a dead script.
  ns.atExit(() => {
    st.stopReason = st.stopReason || "script killed";
    closeSocket(1000, "runtime exiting");
  });
  say(`runtime ${RUNTIME_VERSION} config ${cfg.configuration} instance ${instanceId} starting; game ${gameInfo.version} (${gameInfo.platform})`);

  let portWrite = null;
  while (!st.stopReason) {
    const now = Date.now();
    if (!st.sock && now >= st.nextOpenAt) openSocket();

    while (st.queue.length) {
      const ev = st.queue.shift();
      if (ev.kind === "open") {
        say(`transport connected to ${pairing.url}`);
      } else if (ev.kind === "msg") {
        if (ev.sock && ev.sock !== st.sock) continue;
        st.lastRx = Date.now();
        await handleText(ev.data);
      } else if (ev.kind === "closed") {
        if (ev.sock !== st.sock) continue; // stale socket
        const wasAuthed = st.authed;
        st.sock = null;
        st.authed = false;
        if (ev.code === 4002) st.stopReason = "protocol version mismatch (close 4002)";
        else if (ev.code === 4001 && st.authFailures >= MAX_AUTH_FAILURES) st.stopReason = "authentication rejected repeatedly; re-pair required";
        else scheduleReconnect(`close ${ev.code}${ev.reason ? " " + ev.reason : ""}${wasAuthed ? "" : " before auth"}`);
      }
    }
    if (st.stopReason) break;

    drainPort();

    const t = Date.now();
    if (st.sock && t - st.lastRx > HEARTBEAT_TIMEOUT_MS) {
      closeSocket(4008, "heartbeat timeout");
      scheduleReconnect("heartbeat timeout");
    }
    if (st.authed && t >= st.nextTelemetryAt && st.telemetryInFlight.size === 0) {
      st.nextTelemetryAt = t + TELEMETRY_INTERVAL_MS;
      beginTelemetry(null);
    }
    for (const [requestId, entry] of st.telemetryInFlight) {
      if (t - entry.startedAt > 20000) ctx.failTelemetry(requestId, "telemetry collection timed out");
    }
    for (const [jobId, w] of st.workers) {
      if (t > w.deadline) {
        st.workers.delete(jobId);
        finishCommand(w.commandId, "failed", { code: "worker_lost", message: "worker did not report before its deadline" });
      }
    }

    // Wake on: timer, inbound socket event, or a write to the result port (agents/workers).
    if (!portWrite) portWrite = ns.port.getHandle(pairing.resultPort).nextWrite().then(() => (portWrite = null));
    await Promise.race([ns.asleep(250), portWrite, new Promise((resolve) => (st.wake = resolve))]);
    st.wake = null;
  }

  say(`runtime stopping: ${st.stopReason}`);
  ns.tprint(`SynthNode prototype runtime stopped: ${st.stopReason}`);
  closeSocket(1000, "runtime stopping");
}
