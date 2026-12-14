#!/usr/bin/env node
// SynthNode runtime boundary experiments — live harness for a LOCAL BROWSER BUILD of Bitburner.
//
// Drives a disposable copy of the game (fresh profile, fresh save) in headless Chromium and acts as
// the official Remote API endpoint. It only uses facilities a player has: the Remote API, the
// Terminal, Options (Remote API, Autoexec, Save) and page reload. It never uses the dev menu, never
// reads the save file and never touches game internals.
//
// Usage:
//   node tools/harness.cjs --dist <bitburner-src checkout root (serves index.html and dist/)> --out <evidence dir>
//
// Requires: Node 18+, Playwright with Chromium, the `ws` package (npm install in this folder).
"use strict";
const fs = require("node:fs");
const path = require("node:path");
const http = require("node:http");
const { chromium } = require("playwright");
const { WebSocketServer } = require("ws");

const argv = Object.fromEntries(
  process.argv.slice(2).reduce((acc, a, i, all) => (a.startsWith("--") ? [...acc, [a.slice(2), all[i + 1]]] : acc), []),
);
const DIST = path.resolve(argv.dist || "dist");
const OUT = path.resolve(argv.out || "evidence/live");
const NS_DIR = path.resolve(__dirname, "..", "netscript", "sn-exp");
const GAME_PORT = 8017;
const RFA_PORT = 12525;
fs.mkdirSync(OUT, { recursive: true });

const transcript = [];
const note = (s) => {
  const line = `${new Date().toISOString()} ${s}`;
  transcript.push(line);
  console.log(line);
};
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// ------------------------------------------------------------------------------------------------
// Static server for the game build (loopback only)
// ------------------------------------------------------------------------------------------------
const MIME = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".json": "application/json", ".png": "image/png", ".svg": "image/svg+xml", ".ico": "image/x-icon", ".woff2": "font/woff2", ".ttf": "font/ttf", ".map": "application/json", ".webmanifest": "application/manifest+json" };
const httpServer = http.createServer((req, res) => {
  const url = decodeURIComponent(new URL(req.url, "http://x").pathname);
  const file = path.join(DIST, url === "/" ? "index.html" : url);
  if (!file.startsWith(DIST) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
    res.writeHead(404).end();
    return;
  }
  res.writeHead(200, { "Content-Type": MIME[path.extname(file)] || "application/octet-stream" });
  fs.createReadStream(file).pipe(res);
});

// ------------------------------------------------------------------------------------------------
// Remote API endpoint (the game is the WebSocket client)
// ------------------------------------------------------------------------------------------------
let rfa = null;
let nextId = 1;
const pending = new Map();
const wss = new WebSocketServer({ host: "127.0.0.1", port: RFA_PORT });
wss.on("connection", (sock, req) => {
  note(`[rfa] game connected, origin ${req.headers.origin}`);
  rfa = sock;
  sock.on("message", (data) => {
    const msg = JSON.parse(String(data));
    const p = pending.get(msg.id);
    if (p) {
      pending.delete(msg.id);
      if (msg.error !== undefined) p.reject(new Error(String(msg.error)));
      else p.resolve(msg.result);
    }
  });
  sock.on("close", () => {
    if (rfa === sock) rfa = null;
    note("[rfa] game disconnected");
  });
});
function call(method, params = {}, timeoutMs = 10000) {
  if (!rfa) return Promise.reject(new Error("Remote API not connected"));
  const id = nextId++;
  rfa.send(JSON.stringify({ jsonrpc: "2.0", id, method, params }));
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    setTimeout(() => {
      if (pending.delete(id)) reject(new Error(`timeout ${method}`));
    }, timeoutMs);
  });
}
async function waitForRfa(ms = 15000) {
  const end = Date.now() + ms;
  while (!rfa && Date.now() < end) await sleep(100);
  if (!rfa) throw new Error("Remote API did not connect");
}

// ------------------------------------------------------------------------------------------------
// Game UI helpers (player-level actions only)
// ------------------------------------------------------------------------------------------------
async function nav(page, name) {
  if (name === "Terminal" && (await page.locator("#terminal-input").count())) return;
  await page.getByText(name, { exact: true }).first().click();
  await sleep(300);
}
async function terminal(page, command, waitMs = 700) {
  await nav(page, "Terminal");
  const before = (await page.locator("#terminal").innerText()).length;
  await page.fill("#terminal-input", command);
  await page.press("#terminal-input", "Enter");
  await sleep(waitMs);
  const text = (await page.locator("#terminal").innerText()).slice(before);
  note(`terminal> ${command}\n${text.trim()}`);
  return text;
}
async function exitTutorial(page) {
  const btn = page.getByRole("button", { name: /Exit Tutorial/i });
  if (await btn.count()) {
    await btn.first().click();
    await sleep(500);
    const confirm = page.getByRole("button", { name: /^(Yes|Confirm)/i });
    if (await confirm.count()) await confirm.first().click();
    await sleep(500);
  }
}
async function closeDialogs(page) {
  for (let i = 0; i < 5; i++) {
    const close = page.locator('[data-testid="CloseIcon"]');
    if (!(await close.count())) return;
    await close.last().click({ timeout: 2000 }).catch(() => {});
    await sleep(300);
  }
}
async function connectRemoteApi(page) {
  await nav(page, "Options");
  await page.getByText("Remote API", { exact: true }).first().click();
  await sleep(300);
  const inputs = page.locator("input[type=text], input:not([type])");
  await inputs.nth(0).fill("127.0.0.1");
  await inputs.nth(1).fill(String(RFA_PORT));
  await page.getByRole("button", { name: "Connect" }).click();
  await waitForRfa();
  await nav(page, "Terminal");
}
async function setAutoexec(page, value) {
  await closeDialogs(page);
  await nav(page, "Options");
  await page.getByText("System", { exact: true }).first().click();
  await sleep(300);
  // The Autoexec field is the first text input on Options > System in v3.0.2.
  const input = page.locator("input[type=text], input:not([type])").first();
  await input.fill(value);
  await sleep(300);
  note(`[ui] autoexec set to '${value}'`);
}
async function saveGame(page) {
  await nav(page, "Options");
  await page.getByRole("button", { name: /^Save/i }).first().click();
  await sleep(1500);
  note("[ui] game saved from Options");
  await nav(page, "Terminal");
}

// ------------------------------------------------------------------------------------------------
// Helpers
// ------------------------------------------------------------------------------------------------
async function readResult(name, timeoutMs = 20000) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    try {
      return JSON.parse(await call("getFile", { filename: `sn-exp/results/${name}.txt`, server: "home" }));
    } catch {
      await sleep(250);
    }
  }
  throw new Error(`result ${name} not produced in ${timeoutMs} ms`);
}
async function runAndRead(page, script, args, resultName, timeoutMs) {
  try {
    await call("deleteFile", { filename: `sn-exp/results/${resultName}.txt`, server: "home" });
  } catch {
    /* absent */
  }
  await terminal(page, `run sn-exp/${script} ${args}`.trim(), 300);
  const r = await readResult(resultName, timeoutMs);
  note(`[result] ${resultName}: ${JSON.stringify(r)}`);
  return r;
}

// ------------------------------------------------------------------------------------------------
// Scenario
// ------------------------------------------------------------------------------------------------
(async () => {
  const results = { environment: {}, ram: {}, remoteApi: {} };
  await new Promise((r) => httpServer.listen(GAME_PORT, "127.0.0.1", r));
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1400, height: 900 } });
  const page = await context.newPage();
  page.on("console", (m) => m.type() === "error" && transcript.push(`[browser console] ${m.text().slice(0, 300)}`));
  let failed = false;
  try {
    await page.goto(`http://127.0.0.1:${GAME_PORT}/index.html`);
    await page.waitForSelector("#terminal-input", { timeout: 90000 });
    await exitTutorial(page);
    results.environment.banner = (await page.locator("#terminal").innerText()).split("\n")[0];
    results.environment.userAgent = await page.evaluate(() => navigator.userAgent);
    note(`game loaded: ${results.environment.banner}`);
    await connectRemoteApi(page);

    // ---- Deploy experiment files to home through the Remote API (no in-game RAM)
    const files = fs.readdirSync(NS_DIR).filter((f) => f.endsWith(".js"));
    for (const f of files) await call("pushFile", { filename: `sn-exp/${f}`, content: fs.readFileSync(path.join(NS_DIR, f), "utf8"), server: "home" });
    note(`[rfa] pushed ${files.length} files to home`);

    // ---- E1: game-native static RAM for every variant (calculateRam == in-game mem)
    for (const f of files.filter((x) => /^(k|p|a|w)-/.test(x))) {
      results.ram[f] = await call("calculateRam", { filename: `sn-exp/${f}`, server: "home" });
    }
    note(`[ram] ${JSON.stringify(results.ram)}`);
    results.memCrossCheck = {};
    for (const f of ["k-exec.js", "k-run-exec.js", "k-elastic.js", "k-exec-zero-cost.js"]) {
      results.memCrossCheck[f] = (await terminal(page, `mem sn-exp/${f}`, 500)).trim();
    }

    // ---- E9: Remote API reach before rooting anything
    const serversBefore = await call("getAllServers");
    results.remoteApi.getAllServersCount = serversBefore.length;
    results.remoteApi.rootedBefore = serversBefore.filter((s) => s.hasAdminRights).map((s) => s.hostname);
    try {
      results.remoteApi.pushToUnrootedCSEC = await call("pushFile", { filename: "sn-exp/w-noop.js", content: fs.readFileSync(path.join(NS_DIR, "w-noop.js"), "utf8"), server: "CSEC" });
      await call("deleteFile", { filename: "sn-exp/w-noop.js", server: "CSEC" });
    } catch (e) {
      results.remoteApi.pushToUnrootedCSEC = `error: ${e.message}`;
    }

    // ---- Fixture: root 0-port hosts (a fresh save owns NUKE.exe)
    results.topology = await runAndRead(page, "x-root.js", "", "topology", 20000);
    const rooted = results.topology.hosts.filter((h) => h.rooted && h.host !== "home").map((h) => h.host);
    const serversAfter = await call("getAllServers");
    results.remoteApi.rootedAfterViaGetAllServers = serversAfter.filter((s) => s.hasAdminRights).map((s) => s.hostname).sort();

    // ---- E9: deploy workers to every rooted host via Remote API (replaces in-game scp)
    const workerFiles = files.filter((f) => f.startsWith("w-"));
    const t0 = Date.now();
    for (const host of rooted) for (const f of workerFiles) await call("pushFile", { filename: `sn-exp/${f}`, content: fs.readFileSync(path.join(NS_DIR, f), "utf8"), server: host });
    results.remoteApi.deployWorkers = { hosts: rooted.length, filesPerHost: workerFiles.length, ms: Date.now() - t0 };
    note(`[rfa] deployed ${workerFiles.length} workers to ${rooted.length} hosts in ${Date.now() - t0} ms`);

    // ---- Experiments (--only-reload yes skips to the reload test)
    if (!argv["only-reload"]) {
    results.ports = await runAndRead(page, "x-ports.js", "", "ports", 10000);
    results.elastic = await runAndRead(page, "x-elastic.js", "", "elastic", 10000);
    await call("deleteFile", { filename: "sn-exp/results/elastic-violate.txt", server: "home" }).catch(() => {});
    const violateTerm = await terminal(page, "run sn-exp/x-elastic-violate.js", 1500);
    results.elasticViolate = { result: await readResult("elastic-violate", 5000), terminalExcerpt: violateTerm.slice(0, 600) };
    const dialog = page.locator(".MuiModal-root").last();
    results.elasticViolate.dialog = (await dialog.count()) ? (await dialog.innerText()).slice(0, 700) : "(no dialog)";
    await closeDialogs(page);
    await sleep(3500); // let w-noop from x-elastic finish
    results.partial = await runAndRead(page, "x-partial.js", "", "partial", 15000);
    await sleep(2500);
    results.launch = {};
    results.launch.n20 = await runAndRead(page, "x-launch.js", "n20 20 write 0 1 0", "launch-n20", 30000);
    await sleep(1000);
    results.launch.n60 = await runAndRead(page, "x-launch.js", "n60 60 write 0 1 0", "launch-n60", 30000);
    await sleep(1000);
    results.launch.n60busyWrite = await runAndRead(page, "x-launch.js", "n60busyWrite 60 write 3000 1 0", "launch-n60busyWrite", 40000);
    await sleep(1000);
    results.launch.n60busyTry = await runAndRead(page, "x-launch.js", "n60busyTry 60 try 3000 1 0", "launch-n60busyTry", 40000);
    await sleep(1500);
    results.launch.n200admission = await runAndRead(page, "x-launch.js", "n200admission 200 try 0 1 0", "launch-n200admission", 40000);
    await sleep(1500);
    results.probeCycle = await runAndRead(page, "x-probe-cycle.js", "5", "probe-cycle", 60000);
    // Weaken on n00dles takes about 200 s at hacking level 1, so both long experiments run side by side.
    for (const n of ["hgw-override", "batch"]) await call("deleteFile", { filename: `sn-exp/results/${n}.txt`, server: "home" }).catch(() => {});
    await terminal(page, "run sn-exp/x-hgw-override.js", 300);
    await terminal(page, "run sn-exp/x-batch.js 3 300 50", 300);
    results.hgwOverride = await readResult("hgw-override", 330000);
    results.batch = await readResult("batch", 330000);
    note(`[result] hgw-override: ${JSON.stringify(results.hgwOverride)}`);
    note(`[result] batch: ${JSON.stringify(results.batch)}`);
    await closeDialogs(page);

    }
    // ---- E7: reload, saved vs temporary scripts, PIDs, autoexec
    await terminal(page, "run sn-exp/k-loop.js", 500);
    results.mix = await runAndRead(page, "x-mix.js", "", "mix", 10000);
    results.psBefore = await runAndRead(page, "x-ps-snapshot.js", "before", "ps-before", 10000);
    await setAutoexec(page, "sn-exp/x-autoexec.js boot");
    await saveGame(page);
    const reloadAt = Date.now();
    await page.reload();
    await page.waitForSelector("#terminal-input", { timeout: 90000 });
    note("[ui] page reloaded");
    await waitForRfa(5000).catch(() => note("[rfa] not reconnected automatically after reload"));
    results.remoteApi.reconnectedAfterReload = !!rfa;
    if (!rfa) await connectRemoteApi(page);
    results.autoexec = await readResult("autoexec", 15000);
    results.autoexec.msAfterReload = results.autoexec.at - reloadAt;
    results.psAfter = await runAndRead(page, "x-ps-snapshot.js", "after", "ps-after", 10000);
    results.kloopStarts = await call("getFile", { filename: "sn-exp/results/kloop-starts.txt", server: "home" });
    await setAutoexec(page, "");
    await saveGame(page);
  } catch (e) {
    failed = true;
    note(`FAILED: ${e.stack || e}`);
    await page.screenshot({ path: path.join(OUT, "failure.png") }).catch(() => {});
  } finally {
    fs.writeFileSync(path.join(OUT, "results.json"), JSON.stringify(results, null, 2));
    fs.writeFileSync(path.join(OUT, "transcript.txt"), transcript.join("\n") + "\n");
    await browser.close();
    wss.close();
    httpServer.close();
    process.exit(failed ? 1 : 0);
  }
})();
