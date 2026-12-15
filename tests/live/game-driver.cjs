#!/usr/bin/env node
// Browser driver for SynthNode live tests. Serves a LOCAL BROWSER BUILD of Bitburner on loopback,
// opens it in headless Chromium with a fresh profile (disposable save) and performs player-level
// actions only: Options › Remote API, Terminal commands, page reload, screenshots. It never uses the
// dev menu, never reads the save and never touches game internals.
//
// Protocol: one JSON command per stdin line; one JSON response per stdout line ({ok, result|error}).
"use strict";
const fs = require("node:fs");
const path = require("node:path");
const http = require("node:http");
const readline = require("node:readline");
const { chromium } = require("playwright");

const DIST = path.resolve(process.argv[2] || "dist");
const GAME_PORT = Number(process.argv[3] || 8017);
const MIME = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".json": "application/json", ".png": "image/png", ".svg": "image/svg+xml", ".ico": "image/x-icon", ".woff2": "font/woff2", ".ttf": "font/ttf", ".map": "application/json", ".webmanifest": "application/manifest+json" };
const server = http.createServer((req, res) => {
  const url = decodeURIComponent(new URL(req.url, "http://x").pathname);
  const file = path.join(DIST, url === "/" ? "index.html" : url);
  if (!file.startsWith(DIST) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) return res.writeHead(404).end();
  res.writeHead(200, { "Content-Type": MIME[path.extname(file)] || "application/octet-stream" });
  fs.createReadStream(file).pipe(res);
});
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let browser, context, page, cdp;

async function nav(name) {
  if (name === "Terminal" && (await page.locator("#terminal-input").count())) return;
  await page.getByText(name, { exact: true }).first().click();
  await sleep(300);
}
async function closeDialogs() {
  for (let i = 0; i < 5; i++) {
    const close = page.locator('[data-testid="CloseIcon"]');
    if (!(await close.count())) return;
    await close.last().click({ timeout: 2000 }).catch(() => {});
    await sleep(200);
  }
}
const handlers = {
  async start() {
    await new Promise((r) => server.listen(GAME_PORT, "127.0.0.1", r));
    browser = await chromium.launch();
    context = await browser.newContext({ viewport: { width: 1400, height: 900 } });
    page = await context.newPage();
    cdp = await context.newCDPSession(page);
    await page.goto(`http://127.0.0.1:${GAME_PORT}/index.html`);
    await page.waitForSelector("#terminal-input", { timeout: 120000 });
    const btn = page.getByRole("button", { name: /Exit Tutorial/i });
    if (await btn.count()) {
      await btn.first().click();
      await sleep(500);
      const c = page.getByRole("button", { name: /^(Yes|Confirm)/i });
      if (await c.count()) await c.first().click();
      await sleep(500);
    }
    return { banner: (await page.locator("#terminal").innerText()).split("\n")[0] };
  },
  async connectRemoteApi({ port }) {
    await closeDialogs();
    await nav("Options");
    await page.getByText("Remote API", { exact: true }).first().click();
    await sleep(300);
    const inputs = page.locator("input[type=text], input:not([type])");
    await inputs.nth(0).fill("127.0.0.1");
    await inputs.nth(1).fill(String(port));
    await page.getByRole("button", { name: "Connect" }).click();
    await sleep(500);
    await nav("Terminal");
    return {};
  },
  async terminal({ text, waitMs = 700 }) {
    await closeDialogs();
    await nav("Terminal");
    const before = (await page.locator("#terminal").innerText()).length;
    await page.fill("#terminal-input", text);
    await page.press("#terminal-input", "Enter");
    await sleep(waitMs);
    return { output: (await page.locator("#terminal").innerText()).slice(before) };
  },
  async terminalText() {
    return { output: await page.locator("#terminal").innerText() };
  },
  async save() {
    await closeDialogs();
    await nav("Options");
    await page.getByRole("button", { name: /^Save/i }).first().click();
    await sleep(1500);
    await nav("Terminal");
    return {};
  },
  async reload() {
    await page.reload();
    await page.waitForSelector("#terminal-input", { timeout: 120000 });
    return {};
  },
  async offline({ value }) {
    await cdp.send("Network.emulateNetworkConditions", { offline: !!value, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
    return {};
  },
  async screenshot({ file }) {
    await page.screenshot({ path: file });
    return {};
  },
  async gameInfo() {
    return { userAgent: await page.evaluate(() => navigator.userAgent) };
  },
  async exit() {
    await browser?.close();
    server.close();
    setTimeout(() => process.exit(0), 50);
    return {};
  },
};

const rl = readline.createInterface({ input: process.stdin });
let chain = Promise.resolve();
rl.on("line", (line) => {
  chain = chain.then(async () => {
    let msg;
    try {
      msg = JSON.parse(line);
      const result = await handlers[msg.cmd](msg);
      process.stdout.write(JSON.stringify({ id: msg.id, ok: true, result }) + "\n");
    } catch (e) {
      process.stdout.write(JSON.stringify({ id: msg?.id, ok: false, error: String(e && e.stack || e) }) + "\n");
    }
  });
});
rl.on("close", () => process.exit(0));
