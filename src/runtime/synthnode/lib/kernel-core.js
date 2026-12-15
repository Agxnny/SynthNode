// synthnode:artifact — SynthNode persistent runtime kernel core. Deployed and verified by SynthNode Desktop.
//
// Responsibilities: connection, mutual authentication, per-message integrity, heartbeats,
// connection-loss detection, plan validation, local and remote launching (ns.exec), owned-process
// termination (ns.kill), job bookkeeping, result collection and fail-closed shutdown.
//
// Chargeable Netscript calls in this module: ns.exec (1.30 GB) and ns.kill (0.50 GB). Everything
// else used here costs 0 GB in Bitburner 3.0.2 (read, write, print, tprint, asleep, atExit,
// port.*, ui.getGameInfo, self). Measured kernel total: see docs/development/RAM.md.
//
// RAM NOTE: identifiers that match Netscript function names are charged even on unrelated objects.
// Never introduce identifiers such as run, connect, scan, ps, hack, grow, weaken, share, probe,
// attempt or getServer in this module.

import {
  bytesToB64,
  b64ToBytes,
  randomBytes,
  randomHex,
  pairingCode,
  keyIdOf,
  hmacKey,
  hmacB64,
  safeEqual,
  transcript,
  deriveSessionKey,
  frameMacText,
} from "./crypto.js";
import {
  PROTOCOL_VERSION,
  RUNTIME_VERSION,
  MAX_MESSAGE_CHARS,
  CONFIG_FILE,
  IDENTITY_FILE,
  CREDENTIAL_FILE,
  PANEL_FILE,
  ID_PATTERN,
  SYSTEM_ID_PATTERN,
  SCRIPTS,
  parseConfig,
  validatePlan,
  scriptArgs,
  isResultItem,
  isOwnedProcess,
} from "./protocol.js";

export const TIMING = {
  heartbeatTimeoutMs: 5000, // no traffic from the desktop for this long = connection lost
  loopMs: 250,
  statusMs: 1000,
  stateMs: 5000,
  pairingRetryMs: 3000,
  authFailureRetryMs: 30000,
  maxBackoffMs: 10000,
};
const NULL_PORT_DATA = "NULL PORT DATA";
const MAX_AUTH_FAILURES = 3;
const RESULT_CACHE = 256;

/** Load or create the game installation identity. Never contains secrets. */
export function loadIdentity(ns, requestedSystemId) {
  let doc = null;
  try {
    doc = JSON.parse(ns.read(IDENTITY_FILE));
  } catch {
    doc = null;
  }
  let changed = false;
  if (!doc || typeof doc.gameInstallId !== "string" || !/^[0-9a-f]{32}$/.test(doc.gameInstallId)) {
    doc = { format: 1, gameInstallId: randomHex(16), systemId: "", createdAt: Date.now() };
    changed = true;
  }
  if (requestedSystemId && SYSTEM_ID_PATTERN.test(requestedSystemId) && requestedSystemId !== doc.systemId) {
    doc.systemId = requestedSystemId;
    changed = true;
  }
  if (typeof doc.systemId !== "string" || !SYSTEM_ID_PATTERN.test(doc.systemId)) {
    doc.systemId = "GAME-" + doc.gameInstallId.slice(0, 6).toUpperCase();
    changed = true;
  }
  if (changed) ns.write(IDENTITY_FILE, JSON.stringify(doc), "w");
  return doc;
}

/** Load the pairing credential, or create a new one when absent or when rotation is requested. */
export async function loadCredential(ns, rotate) {
  if (!rotate) {
    try {
      const doc = JSON.parse(ns.read(CREDENTIAL_FILE));
      const key = b64ToBytes(doc.key);
      if (key.length === 32) return { key, keyId: await keyIdOf(key), created: false };
    } catch {
      /* absent or damaged: create */
    }
  }
  const key = randomBytes(32);
  const keyId = await keyIdOf(key);
  ns.write(CREDENTIAL_FILE, JSON.stringify({ format: 1, keyId, key: bytesToB64(key), createdAt: Date.now() }), "w");
  return { key, keyId, created: true };
}

export function printPairingCode(ns, cred, identity) {
  ns.tprint(
    [
      "",
      "SynthNode pairing code (enter it in SynthNode Desktop > Connections; keep it private):",
      "",
      "    " + pairingCode(cred.key),
      "",
      `Game system: ${identity.systemId}   key id: ${cred.keyId}`,
      "This code is stored in synthnode/credential.txt on home. Other scripts can read it and it is included in save exports.",
    ].join("\n"),
  );
}

/**
 * Create a kernel instance. `env` allows tests to inject a WebSocket implementation and clock.
 * Returns { loop(), state } — loop() resolves when the kernel stops.
 */
export function createKernel(ns, options, env = {}) {
  const Socket = env.WebSocket || globalThis.WebSocket;
  const clock = env.now || (() => Date.now());
  const say = (text) => ns.print(`${new Date(clock()).toISOString()} ${text}`);

  const config = options.config;
  const identity = options.identity;
  const cred = options.credential;
  const instanceId = randomHex(16);
  const tag = instanceId.slice(0, 8);
  const startedAt = clock();
  const gameInfo = ns.ui.getGameInfo();

  const st = {
    sock: null,
    authed: false,
    phase: "connecting", // connecting | authenticating | pairing | authenticated | rejected | stopped
    lastRx: 0,
    queue: [],
    wake: null,
    nextOpenAt: 0,
    attempts: 0,
    authFailures: 0,
    stopReason: "",
    connectionId: "",
    serverNonce: "",
    clientNonce: "",
    desktop: null, // { installId, systemId, version }
    sessionKey: null,
    txSeq: 0,
    rxSeq: 0,
    sendChain: Promise.resolve(),
    automation: "stopped", // running | paused | stopped
    jobs: new Map(), // jobId -> { pid, host, script, kind, threads, planId, stepId, launchedAt, deadline }
    jobCounter: 0,
    results: new Map(), // command id -> cached reply (duplicate protection)
    observedOwned: new Map(), // pid -> { host, filename } reported by probes in this instance
    lastShutdown: null,
    nextStatusAt: 0,
    nextStateAt: 0,
    panelPid: 0,
    lastLatencyMs: null,
    deferredLog: [], // messages produced in async continuations; printed by the main loop
  };

  const notify = () => {
    if (st.wake) {
      const w = st.wake;
      st.wake = null;
      w();
    }
  };

  // ------------------------------------------------------------------ transport
  const sendRaw = (obj) => {
    if (!st.sock || st.sock.readyState !== 1) return false;
    const text = JSON.stringify(obj);
    if (text.length > MAX_MESSAGE_CHARS) {
      say(`dropped oversized outbound ${obj.type}`);
      return false;
    }
    st.sock.send(text);
    return true;
  };

  /** Authenticated send: sequence number and HMAC over the exact body string; strictly ordered. */
  const send = (body) => {
    if (!st.authed) return;
    const sock = st.sock;
    const key = st.sessionKey;
    st.sendChain = st.sendChain
      .then(async () => {
        if (st.sock !== sock || !st.authed || st.sessionKey !== key) return;
        const text = JSON.stringify(body);
        if (text.length > MAX_MESSAGE_CHARS) {
          st.deferredLog.push(`dropped oversized outbound ${body.type}`);
          return;
        }
        st.txSeq += 1;
        const seq = st.txSeq;
        const mac = await hmacB64(key, frameMacText("r2d", seq, text));
        if (st.sock === sock && sock.readyState === 1) sock.send(JSON.stringify({ v: 1, s: seq, m: mac, b: text }));
      })
      .catch((e) => st.deferredLog.push(`send failed: ${e}`));
  };

  const closeSocket = (code, reason) => {
    const s = st.sock;
    st.sock = null;
    st.authed = false;
    st.sessionKey = null;
    if (s) {
      s.onopen = s.onmessage = s.onclose = s.onerror = null;
      try {
        s.close(code, reason);
      } catch {
        /* already closed */
      }
    }
  };

  const scheduleReconnect = (why, delayOverride) => {
    st.attempts += 1;
    const base = Math.min(TIMING.maxBackoffMs, 500 * 2 ** Math.min(st.attempts - 1, 6));
    const delay = delayOverride ?? Math.round(base * (0.5 + Math.random() * 0.5));
    st.nextOpenAt = clock() + delay;
    if (st.attempts <= 3 || st.attempts % 20 === 0) say(`${why}; reconnecting in ${delay} ms (attempt ${st.attempts})`);
  };

  const openSocket = () => {
    if (st.stopReason) return;
    let s;
    try {
      s = new Socket(config.url);
    } catch (e) {
      scheduleReconnect(`open failed: ${e}`);
      return;
    }
    st.sock = s;
    st.phase = "connecting";
    st.lastRx = clock();
    s.onopen = () => {
      st.queue.push({ kind: "open", sock: s });
      notify();
    };
    s.onmessage = (ev) => {
      st.queue.push({ kind: "msg", data: ev.data, sock: s });
      notify();
    };
    s.onclose = (ev) => {
      st.queue.push({ kind: "closed", code: ev.code, reason: ev.reason, sock: s });
      notify();
    };
    s.onerror = () => {
      /* a close event follows */
    };
  };

  // ------------------------------------------------------------------ jobs
  const killJob = (jobId) => {
    const job = st.jobs.get(jobId);
    if (!job) return false;
    let ok = false;
    try {
      ok = ns.kill(job.pid);
    } catch {
      ok = false;
    }
    st.jobs.delete(jobId);
    return ok;
  };

  /** Terminate every owned automation job. Uses only functions already paid for (kill). */
  const terminateAll = () => {
    let killed = 0;
    let gone = 0;
    for (const jobId of [...st.jobs.keys()]) {
      if (killJob(jobId)) killed += 1;
      else gone += 1;
    }
    return { killed, alreadyEnded: gone };
  };

  /** Fail closed: stop automation, invalidate pending work, terminate owned jobs. */
  const failClosed = (reason) => {
    const detectedAt = clock();
    const lastRx = st.lastRx;
    const wasAutomation = st.automation;
    st.automation = "stopped";
    const counts = terminateAll();
    const doneAt = clock();
    st.lastShutdown = {
      reason,
      lastRxAt: lastRx,
      detectedAt,
      completedAt: doneAt,
      silenceMs: detectedAt - lastRx,
      shutdownMs: doneAt - detectedAt,
      automationBefore: wasAutomation,
      ...counts,
    };
    say(`connection lost (${reason}): automation stopped, ${counts.killed} owned job(s) terminated, ${counts.alreadyEnded} already ended`);
  };

  const launchStep = (plan, step) => {
    const def = SCRIPTS[step.script];
    st.jobCounter += 1;
    const jobId = `sn-${tag}-${st.jobCounter}`;
    let pid = 0;
    let error = "";
    try {
      pid = ns.exec(def.file, step.host, { threads: step.threads, temporary: true }, ...scriptArgs(step, config.resultPort, jobId));
    } catch (e) {
      error = String(e).slice(0, 200);
    }
    if (!pid) {
      return { id: step.id, ok: false, jobId, error: error || "launch refused by the game (insufficient RAM, missing file or no root access)" };
    }
    const now = clock();
    st.jobs.set(jobId, {
      pid,
      host: step.host,
      script: step.script,
      kind: def.kind,
      threads: step.threads,
      planId: plan.id,
      stepId: step.id,
      launchedAt: now,
      deadline: now + (step.delayMs ?? 0) + (step.maxMs ?? 60000),
    });
    return { id: step.id, ok: true, jobId, pid, launchedAt: now };
  };

  // ------------------------------------------------------------------ commands
  const reply = (id, status, payload) => {
    const r = { type: "reply", id, status, at: clock() };
    if (status === "ok") r.data = payload;
    else r.error = payload;
    st.results.set(id, r);
    while (st.results.size > RESULT_CACHE) st.results.delete(st.results.keys().next().value);
    send(r);
  };

  const stateBody = () => ({
    type: "state",
    at: clock(),
    automation: st.automation,
    jobs: st.jobs.size,
    jobsByKind: [...st.jobs.values()].reduce((a, j) => ((a[j.kind] = (a[j.kind] || 0) + 1), a), {}),
    kernelRam: safeRamUsage(),
    uptimeMs: clock() - startedAt,
    panelPid: st.panelPid,
  });

  const safeRamUsage = () => {
    try {
      return ns.self().ramUsage;
    } catch {
      return null;
    }
  };

  const handleCommand = (msg) => {
    if (typeof msg.id !== "string" || !ID_PATTERN.test(msg.id)) {
      send({ type: "error", code: "invalid_id", message: "command id missing or malformed" });
      return;
    }
    if (st.results.has(msg.id)) {
      send({ ...st.results.get(msg.id), duplicate: true });
      return;
    }
    switch (msg.type) {
      case "plan": {
        const v = validatePlan(msg, { connectionId: st.connectionId, now: clock(), automation: st.automation });
        if (!v.ok) {
          reply(msg.id, "rejected", { code: v.code, message: v.message });
          return;
        }
        const steps = [];
        for (const step of msg.steps) {
          const r = launchStep(msg, step);
          steps.push(r);
          if (!r.ok && msg.onFailure === "stop") break;
        }
        reply(msg.id, "ok", { steps });
        return;
      }
      case "control": {
        const action = msg.action;
        if (!["run", "pause", "stop"].includes(action)) {
          reply(msg.id, "rejected", { code: "invalid_action", message: "action must be run, pause or stop" });
          return;
        }
        let counts = null;
        if (action === "run") st.automation = "running";
        if (action === "pause") st.automation = "paused";
        if (action === "stop") {
          st.automation = "stopped";
          counts = terminateAll();
        }
        say(`automation ${st.automation} (desktop request)`);
        reply(msg.id, "ok", { automation: st.automation, ...(counts || {}) });
        send(stateBody());
        return;
      }
      case "cancel": {
        const ids = Array.isArray(msg.jobIds) ? msg.jobIds.filter((j) => typeof j === "string") : [];
        const out = ids.map((j) => ({ jobId: j, known: st.jobs.has(j), killed: killJob(j) }));
        reply(msg.id, "ok", { jobs: out });
        return;
      }
      case "reap": {
        // Terminate SynthNode processes left by an earlier kernel instance. Only PIDs that a probe of
        // this instance reported as SynthNode-owned (file and job tag) are eligible.
        const pids = Array.isArray(msg.pids) ? msg.pids.filter((p) => Number.isInteger(p)).slice(0, 2000) : [];
        const out = pids.map((pid) => {
          if (!st.observedOwned.has(pid)) return { pid, killed: false, reason: "not observed as SynthNode-owned" };
          let killed = false;
          try {
            killed = ns.kill(pid);
          } catch {
            killed = false;
          }
          st.observedOwned.delete(pid);
          return { pid, killed };
        });
        reply(msg.id, "ok", { pids: out });
        return;
      }
      case "query": {
        reply(msg.id, "ok", {
          jobs: [...st.jobs.entries()].map(([jobId, j]) => ({ jobId, ...j })),
          automation: st.automation,
          lastShutdown: st.lastShutdown,
        });
        return;
      }
      case "identity.set": {
        if (typeof msg.systemId !== "string" || !SYSTEM_ID_PATTERN.test(msg.systemId)) {
          reply(msg.id, "rejected", { code: "invalid_system_id", message: "1-32 characters: letters, digits, space, _ . -" });
          return;
        }
        identity.systemId = msg.systemId;
        ns.write(IDENTITY_FILE, JSON.stringify(identity), "w");
        reply(msg.id, "ok", { systemId: identity.systemId });
        return;
      }
      case "panel": {
        if (msg.show) {
          // (Re)start the panel. The kernel cannot cheaply tell whether the player closed it, so an
          // earlier panel instance is ended first (kill of an ended pid is harmless) and a fresh one started.
          if (st.panelPid) {
            try {
              ns.kill(st.panelPid);
            } catch {
              /* ended */
            }
          }
          try {
            st.panelPid = ns.exec(PANEL_FILE, "home", { threads: 1, temporary: true }, config.statusPort) || 0;
          } catch {
            st.panelPid = 0;
          }
          if (!st.panelPid) {
            reply(msg.id, "failed", { code: "launch_failed", message: "panel could not start (insufficient RAM on home or file missing)" });
            return;
          }
        } else if (st.panelPid) {
          try {
            ns.kill(st.panelPid);
          } catch {
            /* ended */
          }
          st.panelPid = 0;
        }
        reply(msg.id, "ok", { panelPid: st.panelPid });
        return;
      }
      case "pairing.rotate": {
        // Replace the pairing key. The new code is printed to the Terminal; this session ends.
        reply(msg.id, "ok", { rotating: true });
        st.rotateRequested = true;
        return;
      }
      default:
        reply(msg.id, "rejected", { code: "unsupported_command", message: "command is not in the allowlist" });
    }
  };

  // ------------------------------------------------------------------ inbound
  const authFields = () => ({
    connectionId: st.connectionId,
    serverNonce: st.serverNonce,
    clientNonce: st.clientNonce,
    desktopInstallId: st.desktop ? st.desktop.installId : "",
    gameInstallId: identity.gameInstallId,
    instanceId,
    keyId: cred.keyId,
    protocol: PROTOCOL_VERSION,
  });

  const authFailure = (why) => {
    st.authFailures += 1;
    st.phase = "rejected";
    closeSocket(4001, "authentication failed");
    if (st.authFailures >= MAX_AUTH_FAILURES) {
      if (st.authFailures === MAX_AUTH_FAILURES) {
        ns.tprint(`WARNING SynthNode: authentication failed ${st.authFailures} times (${why}). Check the pairing in SynthNode Desktop, or run 'run synthnode/kernel.js --new-key' to pair again. Retrying every ${TIMING.authFailureRetryMs / 1000} s.`);
      }
      scheduleReconnect(`authentication failed (${why})`, TIMING.authFailureRetryMs);
    } else {
      scheduleReconnect(`authentication failed (${why})`);
    }
  };

  const handlePreAuth = async (msg) => {
    switch (msg.type) {
      case "challenge": {
        if (!(msg.minProtocol <= PROTOCOL_VERSION && PROTOCOL_VERSION <= msg.maxProtocol)) {
          st.stopReason = `desktop supports protocol ${msg.minProtocol}-${msg.maxProtocol}; this runtime speaks ${PROTOCOL_VERSION}. Update the runtime from SynthNode Desktop.`;
          sendRaw({ type: "error", code: "protocol_unsupported", message: st.stopReason });
          return;
        }
        if (typeof msg.connectionId !== "string" || typeof msg.nonce !== "string" || !msg.desktop || typeof msg.desktop.installId !== "string") {
          sendRaw({ type: "error", code: "malformed", message: "challenge incomplete" });
          return;
        }
        st.phase = "authenticating";
        st.connectionId = msg.connectionId;
        st.serverNonce = msg.nonce;
        st.clientNonce = bytesToB64(randomBytes(32));
        st.desktop = {
          installId: String(msg.desktop.installId).slice(0, 64),
          systemId: String(msg.desktop.systemId || "").slice(0, 32),
          version: String(msg.desktop.version || "").slice(0, 32),
        };
        const k = await hmacKey(cred.key);
        const mac = await hmacB64(k, transcript("synthnode/auth/runtime/v1", authFields()));
        sendRaw({
          type: "hello",
          protocol: PROTOCOL_VERSION,
          runtime: {
            gameInstallId: identity.gameInstallId,
            systemId: identity.systemId,
            instanceId,
            version: RUNTIME_VERSION,
            pid: ns.pid,
            startedAt,
          },
          game: gameInfo,
          keyId: cred.keyId,
          clientNonce: st.clientNonce,
          mac,
          lastShutdown: st.lastShutdown,
        });
        return;
      }
      case "auth_ok": {
        if (st.phase !== "authenticating") return;
        const k = await hmacKey(cred.key);
        const expected = await hmacB64(k, transcript("synthnode/auth/desktop/v1", authFields()));
        if (!safeEqual(expected, msg.proof)) {
          say("desktop failed to prove possession of the pairing key");
          authFailure("desktop proof invalid");
          return;
        }
        st.sessionKey = await hmacKey(await deriveSessionKey(cred.key, authFields()));
        st.txSeq = 0;
        st.rxSeq = 0;
        st.authed = true;
        st.phase = "authenticated";
        st.attempts = 0;
        st.authFailures = 0;
        st.automation = "stopped"; // the desktop reconciles before it resumes automation
        say(`authenticated with desktop ${st.desktop.systemId} (connection ${st.connectionId})`);
        send(stateBody());
        return;
      }
      case "pairing_required":
        st.phase = "pairing";
        closeSocket(1000, "pairing pending");
        scheduleReconnect("desktop has no pairing for this game yet; enter the pairing code in SynthNode Desktop", TIMING.pairingRetryMs);
        return;
      case "auth_failed":
        say(`desktop rejected authentication (${msg.code || "unknown"})`);
        authFailure(msg.code || "rejected");
        return;
      case "error":
        say(`desktop error ${msg.code}: ${msg.message}`);
        if (msg.code === "protocol_unsupported") st.stopReason = "protocol version mismatch reported by desktop; update the runtime from SynthNode Desktop";
        return;
      default:
        // Anything else before authentication is ignored: no command is ever executed unauthenticated.
        return;
    }
  };

  const handleFrame = async (text) => {
    let frame;
    try {
      frame = JSON.parse(text);
    } catch {
      frame = null;
    }
    if (!frame || frame.v !== 1 || !Number.isInteger(frame.s) || typeof frame.m !== "string" || typeof frame.b !== "string") {
      say("integrity failure: unauthenticated frame on an authenticated session");
      closeSocket(4003, "integrity failure");
      failClosed("integrity failure");
      scheduleReconnect("integrity failure");
      return;
    }
    const key = st.sessionKey;
    const expected = await hmacB64(key, frameMacText("d2r", frame.s, frame.b));
    if (st.sessionKey !== key) return; // session changed while verifying
    if (!safeEqual(expected, frame.m) || frame.s <= st.rxSeq) {
      say(frame.s <= st.rxSeq ? "replayed or reordered frame rejected" : "frame MAC invalid");
      closeSocket(4003, "integrity failure");
      failClosed("integrity failure");
      scheduleReconnect("integrity failure");
      return;
    }
    st.rxSeq = frame.s;
    let msg;
    try {
      msg = JSON.parse(frame.b);
    } catch {
      send({ type: "error", code: "malformed", message: "body is not JSON" });
      return;
    }
    if (!msg || typeof msg.type !== "string") return;
    if (msg.type === "hb") {
      if (typeof msg.rtt === "number") st.lastLatencyMs = msg.rtt;
      send({ type: "hb_ack", t: msg.t, at: clock() });
      return;
    }
    handleCommand(msg);
  };

  const handleText = async (text) => {
    if (typeof text !== "string" || text.length > MAX_MESSAGE_CHARS) return;
    if (st.authed) {
      await handleFrame(text);
      return;
    }
    let msg;
    try {
      msg = JSON.parse(text);
    } catch {
      return;
    }
    if (msg && typeof msg.type === "string") await handlePreAuth(msg);
  };

  // ------------------------------------------------------------------ results port
  const drainResults = () => {
    const handle = ns.port.getHandle(config.resultPort);
    for (let i = 0; i < 500 && !handle.isEmpty(); i++) {
      const item = handle.read();
      if (item === NULL_PORT_DATA) break;
      if (!isResultItem(item)) continue;
      const job = st.jobs.get(item.jobId);
      if (!job) continue; // foreign, stale or from a terminated job
      if (item.kind === "done") st.jobs.delete(item.jobId);
      if (job.script === "p.network" && item.data && Array.isArray(item.data.hosts)) {
        for (const h of item.data.hosts) {
          for (const p of h.processes || []) {
            if (isOwnedProcess(p) && !st.jobs.has(p.args[1])) st.observedOwned.set(p.pid, { host: h.hostname, filename: p.filename });
          }
        }
      }
      send({ type: "job", jobId: item.jobId, script: job.script, host: job.host, threads: job.threads, planId: job.planId, stepId: job.stepId, kind: item.kind, ok: item.ok !== false, data: item.data ?? null, error: item.error ?? null, at: clock() });
    }
  };

  const expireJobs = (t) => {
    for (const [jobId, job] of st.jobs) {
      if (t > job.deadline) {
        const killed = killJob(jobId);
        send({ type: "job", jobId, script: job.script, host: job.host, threads: job.threads, planId: job.planId, stepId: job.stepId, kind: "lost", ok: false, data: null, error: killed ? "deadline exceeded; terminated" : "no result before deadline", at: t });
      }
    }
  };

  const publishStatus = (t) => {
    const handle = ns.port.getHandle(config.statusPort);
    handle.clear();
    handle.write({
      sn: 1,
      at: t,
      instanceId,
      gameSystemId: identity.systemId,
      desktopSystemId: st.desktop ? st.desktop.systemId : "",
      phase: st.phase,
      authenticated: st.authed,
      automation: st.automation,
      jobs: st.jobs.size,
      workers: [...st.jobs.values()].filter((j) => j.kind === "worker").reduce((a, j) => a + j.threads, 0),
      managedRam: null,
      kernelRam: safeRamUsage(),
      latencyMs: st.lastLatencyMs,
      version: RUNTIME_VERSION,
      lastShutdown: st.lastShutdown ? st.lastShutdown.reason : "",
    });
  };

  // ------------------------------------------------------------------ main loop
  const loop = async () => {
    ns.atExit(() => {
      st.stopReason = st.stopReason || "kernel terminated";
      st.automation = "stopped";
      terminateAll();
      closeSocket(1000, "runtime exiting");
      // Mark the status as ended so a restarted kernel (and the panel) do not mistake it for a live one.
      try {
        const handle = ns.port.getHandle(config.statusPort);
        handle.clear();
        handle.write({ sn: 1, at: clock(), instanceId, ended: true, phase: "ended", authenticated: false, automation: "stopped", jobs: 0, workers: 0, gameSystemId: identity.systemId, desktopSystemId: "", version: RUNTIME_VERSION, lastShutdown: st.stopReason });
      } catch (_) { /* best effort */ }
    });
    say(`SynthNode kernel ${RUNTIME_VERSION} instance ${instanceId} starting; game ${gameInfo.version} (${gameInfo.platform}); system ${identity.systemId}`);
    let portWait = null;
    while (!st.stopReason) {
      const now = clock();
      if (!st.sock && now >= st.nextOpenAt) openSocket();

      while (st.queue.length) {
        const ev = st.queue.shift();
        if (ev.sock !== st.sock) continue; // event from a socket we already abandoned
        if (ev.kind === "open") {
          st.lastRx = clock();
        } else if (ev.kind === "msg") {
          st.lastRx = clock();
          await handleText(ev.data);
        } else if (ev.kind === "closed") {
          const wasAuthed = st.authed;
          st.sock = null;
          st.authed = false;
          st.sessionKey = null;
          if (wasAuthed) failClosed(`socket closed (${ev.code})`);
          if (ev.code === 4002) st.stopReason = "protocol version mismatch; update the runtime from SynthNode Desktop";
          else if (ev.code === 4009) {
            st.phase = "connecting";
            scheduleReconnect("desktop refused a second runtime while another is active");
          } else if (st.phase !== "pairing" && st.phase !== "rejected") scheduleReconnect(`connection closed (${ev.code})`);
        }
        if (st.stopReason) break;
      }
      if (st.stopReason) break;

      while (st.deferredLog.length) say(st.deferredLog.shift());
      const t = clock();
      if (st.sock && t - st.lastRx > TIMING.heartbeatTimeoutMs) {
        const wasAuthed = st.authed;
        closeSocket(4008, "heartbeat timeout");
        if (wasAuthed) failClosed("heartbeat timeout");
        scheduleReconnect("heartbeat timeout");
      }
      if (st.authed) {
        drainResults();
        expireJobs(t);
        if (t >= st.nextStateAt) {
          st.nextStateAt = t + TIMING.stateMs;
          send(stateBody());
        }
      } else {
        // Not authenticated: discard results so that nothing stale is reported later.
        const handle = ns.port.getHandle(config.resultPort);
        if (!handle.isEmpty()) handle.clear();
      }
      if (st.rotateRequested) {
        st.rotateRequested = false;
        await st.sendChain; // deliver the acknowledgement before the session ends
        closeSocket(1000, "pairing key rotated");
        failClosed("pairing key rotated");
        const next = await loadCredential(ns, true);
        cred.key = next.key;
        cred.keyId = next.keyId;
        printPairingCode(ns, cred, identity);
        st.phase = "pairing";
        scheduleReconnect("pairing key rotated", TIMING.pairingRetryMs);
      }
      if (t >= st.nextStatusAt) {
        st.nextStatusAt = t + TIMING.statusMs;
        try {
          publishStatus(t);
        } catch (e) {
          say(`status publish failed: ${e}`);
        }
      }

      if (!portWait) portWait = ns.port.getHandle(config.resultPort).nextWrite().then(() => (portWait = null));
      await Promise.race([ns.asleep(TIMING.loopMs), portWait, new Promise((resolve) => (st.wake = resolve))]);
      st.wake = null;
    }
    say(`kernel stopping: ${st.stopReason}`);
    failClosed(st.stopReason);
    closeSocket(1000, "runtime stopping");
    ns.tprint(`SynthNode kernel stopped: ${st.stopReason}`);
  };

  return { loop, state: st, instanceId };
}

export function parseFlags(args) {
  const out = { newKey: false, showCode: false, systemId: "" };
  for (let i = 0; i < args.length; i++) {
    const a = String(args[i]);
    if (a === "--new-key") out.newKey = true;
    else if (a === "--show-code") out.showCode = true;
    else if (a === "--system-id" && i + 1 < args.length) out.systemId = String(args[++i]);
  }
  return out;
}

/** Entry used by synthnode/kernel.js. */
export async function kernelMain(ns, env = {}) {
  ns.disableLog("ALL");
  const flags = parseFlags(ns.args);
  const config = parseConfig(ns.read(CONFIG_FILE));
  if (config.error) {
    ns.tprint(`ERROR SynthNode: ${config.error}`);
    return;
  }
  if (!globalThis.crypto || !crypto.subtle) {
    ns.tprint("ERROR SynthNode: Web Crypto is unavailable in this environment; the runtime cannot authenticate.");
    return;
  }
  // Refuse to start a second kernel for the same game: the status port carries a fresh timestamp
  // while a kernel is alive.
  const status = ns.port.getHandle(config.statusPort).peek();
  const now = env.now ? env.now() : Date.now();
  if (status && status.sn === 1 && !status.ended && typeof status.at === "number" && now - status.at < 3000 && !flags.showCode) {
    ns.tprint("SynthNode kernel is already running (" + status.instanceId + "). Kill it first to restart it.");
    return;
  }
  const identity = loadIdentity(ns, flags.systemId);
  const credential = await loadCredential(ns, flags.newKey);
  if (flags.showCode || credential.created) printPairingCode(ns, credential, identity);
  if (flags.showCode) return;
  if (flags.newKey) {
    // One-shot: rotate, print, exit. Running on would make the game restore this process with
    // --new-key after a reload and silently rotate the key again.
    ns.tprint("SynthNode: a new pairing key was generated. Enter the code above in SynthNode Desktop, then start the runtime with: run synthnode/kernel.js");
    return;
  }
  const kernel = createKernel(ns, { config, identity, credential }, env);
  await kernel.loop();
}
