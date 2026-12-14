#!/usr/bin/env node
// SynthNode communication feasibility prototype — automated live harness for the BROWSER build of
// Bitburner. It drives a real copy of the game in headless Chromium (Playwright) and the .NET
// prototype host together, and records what happened. It does not modify the game: it only uses
// the game's own UI (Options > Remote API, the Terminal and the script editor) as a player would.
//
// Use only with a disposable save (a fresh browser profile is created for every run).
//
// Usage:
//   node live-browser-harness.cjs --game-url http://127.0.0.1:8017/index.html \
//        --host-dll <path to SynthNode.Proto.Host.dll> --out <evidence dir> [--include-soft-reset yes]
//
// --include-soft-reset yes performs an in-game Soft Reset (augmentation-style reset) to test reset
// detection. Never point the harness at a real save.
//
// Requires: Node 18+, Playwright with Chromium, .NET 10 runtime.
"use strict";
const { spawn } = require("node:child_process");
const fs = require("node:fs");
const path = require("node:path");
const { chromium } = require("playwright");

const argv = Object.fromEntries(
  process.argv.slice(2).reduce((acc, a, i, all) => (a.startsWith("--") ? [...acc, [a.slice(2), all[i + 1]]] : acc), []),
);
const GAME_URL = argv["game-url"] || "http://127.0.0.1:8017/index.html";
const HOST_DLL = argv["host-dll"];
const OUT = path.resolve(argv.out || "live-evidence");
const NETSCRIPT_DIR = path.resolve(argv["netscript-dir"] || path.join(__dirname, "..", "netscript"));
if (!HOST_DLL) throw new Error("--host-dll is required");
fs.mkdirSync(OUT, { recursive: true });

const transcript = [];
const note = (s) => {
  const line = `${new Date().toISOString()} [harness] ${s}`;
  transcript.push(line);
  console.log(line);
};

// ------------------------------------------------------------------------------------------
// Desktop prototype host process
// ------------------------------------------------------------------------------------------
class HostProcess {
  constructor(label) {
    this.label = label;
    this.lines = [];
    this.proc = spawn("dotnet", [HOST_DLL, "--pairing-file", path.join(OUT, "pairing.key"), "--netscript-dir", NETSCRIPT_DIR], {
      stdio: ["pipe", "pipe", "pipe"],
    });
    let buf = "";
    const onData = (d) => {
      buf += d.toString();
      let i;
      while ((i = buf.indexOf("\n")) >= 0) {
        const line = buf.slice(0, i);
        buf = buf.slice(i + 1);
        this.lines.push(line);
        transcript.push(`[host:${label}] ${line}`);
        console.log(`[host:${label}] ${line}`);
      }
    };
    this.proc.stdout.on("data", onData);
    this.proc.stderr.on("data", onData);
    this.exited = new Promise((r) => this.proc.on("exit", r));
  }
  mark() {
    return this.lines.length;
  }
  async waitFor(re, timeoutMs = 30000, from = 0) {
    const deadline = Date.now() + timeoutMs;
    while (Date.now() < deadline) {
      for (let i = from; i < this.lines.length; i++) if (re.test(this.lines[i])) return this.lines[i];
      await sleep(100);
    }
    throw new Error(`host:${this.label} timed out waiting for ${re}`);
  }
  async run(cmd, timeoutMs = 30000) {
    const m = this.mark();
    this.proc.stdin.write(cmd + "\n");
    const verb = cmd.split(" ")[0];
    await this.waitFor(new RegExp(`\\[console *\\] done ${verb.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}$`), timeoutMs, m);
    return this.lines.slice(m);
  }
  async stop() {
    this.proc.stdin.write("quit\n");
    await Promise.race([this.exited, sleep(5000)]);
    this.proc.kill();
  }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// ------------------------------------------------------------------------------------------
// Game UI helpers
// ------------------------------------------------------------------------------------------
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
  const term = page.locator("#terminal");
  const text = (await term.count()) ? (await term.innerText()).slice(before) : "(terminal replaced by another screen)";
  note(`terminal> ${command}\n${text.trim()}`);
  return text;
}

async function connectRemoteApi(page, port) {
  await nav(page, "Options");
  await page.getByText("Remote API", { exact: true }).first().click();
  await sleep(300);
  const inputs = page.locator("input[type=text], input:not([type])");
  // Hostname, Port, Reconnection delay (order as rendered in v3.0.2).
  await inputs.nth(0).fill("127.0.0.1");
  await inputs.nth(1).fill(String(port));
  await page.getByRole("button", { name: "Connect" }).click();
  await sleep(1000);
}

async function createPlayerFile(page, filename, content) {
  // Simulates pre-existing player work, created through the game's own editor.
  await terminal(page, `nano ${filename}`, 1500);
  await page.locator(".monaco-editor .view-lines").first().click();
  await page.keyboard.press("Control+A");
  await page.keyboard.press("Delete");
  await page.keyboard.insertText(content);
  await sleep(300);
  await page.getByText("Save", { exact: true }).last().click();
  await sleep(500);
  await page.getByText("Terminal", { exact: true }).last().click();
  await sleep(500);
}

// ------------------------------------------------------------------------------------------
// Scenario
// ------------------------------------------------------------------------------------------
(async () => {
  const results = {};
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1400, height: 900 } });
  const page = await context.newPage();
  page.on("console", (m) => m.type() === "error" && transcript.push(`[browser console] ${m.text().slice(0, 300)}`));
  let host = new HostProcess("1");
  try {
    await host.waitFor(/Runtime endpoint/, 30000);
    await page.goto(GAME_URL);
    await page.waitForSelector("#terminal-input", { timeout: 60000 });
    // A fresh save starts the tutorial, which blocks most terminal commands.
    const exitTutorial = page.getByRole("button", { name: /Exit Tutorial/i });
    if (await exitTutorial.count()) {
      await exitTutorial.first().click();
      await sleep(500);
      const confirm = page.getByRole("button", { name: /^(Yes|Confirm)/i });
      if (await confirm.count()) await confirm.first().click();
      await sleep(500);
    }
    results.gameBanner = (await page.locator("#terminal").innerText()).split("\n")[0];
    results.userAgent = await page.evaluate(() => navigator.userAgent);
    results.isSecureContext = await page.evaluate(() => window.isSecureContext);
    note(`game loaded: ${results.gameBanner}; secure context ${results.isSecureContext}`);

    // Pre-existing player files that must survive untouched.
    await createPlayerFile(page, "player-script.js", "export async function main(ns) { ns.tprint('player script'); }");
    await createPlayerFile(page, "synthnode-proto/player-notes.txt", "player-owned file inside the prototype folder");

    // ---- Official Remote API -------------------------------------------------------------
    const m0 = host.mark();
    await connectRemoteApi(page, 12525);
    await host.waitFor(/game connected to Remote API/, 15000, m0);
    for (const c of ["probe", "deploy", "list", "ram", "update", "verify"]) await host.run(c, 60000);

    // ---- Game-native RAM breakdown via the in-game terminal ------------------------------
    for (const s of ["runtime-a.js", "runtime-b.js", "agent-telemetry.js", "agent-reset.js", "worker.js", "lib.js"]) {
      results[`mem:${s}`] = (await terminal(page, `mem synthnode-proto/${s}`)).trim();
    }
    results.freeBefore = (await terminal(page, "free")).trim();

    // ---- Configuration A -----------------------------------------------------------------
    for (const cfg of ["a", "b"]) {
      const script = `synthnode-proto/runtime-${cfg}.js`;
      let m = host.mark();
      await terminal(page, `run ${script}`);
      await host.waitFor(/runtime AUTHENTICATED/, 30000, m);
      await host.run("wait-telemetry 1 20", 30000);
      results[`free:${cfg}:runtime-only`] = (await terminal(page, "free")).trim();
      await host.run("ping");
      await host.run("sleep 1");
      await host.run("telemetry");
      await host.run("sleep 2");
      await host.run(`log hello from the SynthNode desktop prototype (config ${cfg.toUpperCase()})`);
      await host.run("worker 100000 0 15");
      await host.run("sleep 2");
      // Peak: a slow worker is running while we sample home RAM.
      await host.run("worker 10 4000 15");
      await sleep(1500);
      results[`free:${cfg}:with-worker`] = (await terminal(page, "free")).trim();
      results[`ps:${cfg}`] = (await terminal(page, "ps")).trim();
      await host.run("sleep 4");
      await host.run("cmd hack {} 5"); // not in allowlist -> rejected
      await host.run('cmd worker.start {"n":-5} 5'); // invalid args -> rejected
      await host.run('cmd log.write {"text":"dup-test"} 5');
      await host.run("dup"); // same id -> cached result, not re-executed
      await host.run("sleep 1");
      await host.run("worker 10 6000 2"); // desktop times out; runtime later reports (late result)
      await host.run("sleep 8");
      // RAM exhaustion: launch more workers than fit (the runtime must report failure, not crash).
      for (let i = 0; i < 4; i++) await host.run("worker 10 3000 10");
      await host.run("sleep 5");
      await host.run("wait-telemetry 3 30", 40000);
      await terminal(page, `tail ${script}`, 1000);
      results[`tail:${cfg}`] = (await page.locator(".react-draggable").last().innerText()).trim();
      note(`script log window:\n${results[`tail:${cfg}`]}`);
      await page.locator('[title="Close window"]').last().click();

      // ---- Recovery: desktop-side drop ----------------------------------------------------
      m = host.mark();
      await host.run("drop");
      await host.waitFor(/re-authenticated .* \(same runtime instance/, 40000, m);

      if (cfg === "a") {
        // ---- External application restart -----------------------------------------------
        note("killing desktop host abruptly (external application crash/restart test)");
        host.proc.kill("SIGKILL");
        await host.exited;
        await sleep(3000);
        host = new HostProcess("2");
        m = host.mark();
        await host.waitFor(/runtime AUTHENTICATED/, 60000, m);
        note("runtime reconnected to restarted desktop host");
        // Remote API: the game auto-reconnects only if a reconnection delay is configured.
        await connectRemoteApi(page, 12525);
        await host.waitFor(/game connected to Remote API/, 15000, m);

        // ---- Removal is refused while the runtime script is running ---------------------
        await host.run("remove", 60000);
        await host.run("deploy", 60000);

        // ---- Runtime restart ------------------------------------------------------------
        m = host.mark();
        await terminal(page, `kill ${script}`);
        await host.waitFor(/closed \(code/, 15000, m);
        await terminal(page, `run ${script}`);
        await host.waitFor(/new runtime instance: runtime restart/, 30000, m);

        // ---- Credential revocation / invalid credential --------------------------------
        m = host.mark();
        await host.run("rotate-key");
        await host.waitFor(/authentication REJECTED/, 30000, m);
        await sleep(15000);
        results.revokedRuntimeTerminal = (await terminal(page, "ps")).trim();
        // Re-pair: deploy writes the new key; restart the runtime.
        await host.run("deploy", 60000);
        await terminal(page, `kill ${script}`);
        m = host.mark();
        await terminal(page, `run ${script}`);
        await host.waitFor(/runtime AUTHENTICATED/, 30000, m);
      }
      await terminal(page, `kill ${script}`);
      await sleep(1000);
    }

    // ---- Progression reset detection (DISPOSABLE SAVE ONLY) ------------------------------
    // Soft Reset is the same reset as installing augmentations. Only run against a throwaway save.
    if (argv["include-soft-reset"] === "yes") {
      let m = host.mark();
      await terminal(page, "run synthnode-proto/runtime-a.js");
      await host.waitFor(/runtime AUTHENTICATED/, 30000, m);
      await host.run("wait-telemetry 1 20", 30000);
      note("performing Soft Reset on the disposable sandbox save");
      await nav(page, "Options");
      await page.getByText("Soft Reset", { exact: true }).click();
      await page.getByText("Confirm", { exact: true }).click();
      await page.waitForSelector("#terminal-input", { timeout: 30000 });
      await host.waitFor(/closed \(code/, 15000, m);
      results.lsAfterSoftReset = (await terminal(page, "ls synthnode-proto")).trim();
      m = host.mark();
      await terminal(page, "run synthnode-proto/runtime-a.js");
      await host.waitFor(/runtime AUTHENTICATED/, 30000, m);
      await host.waitFor(/GAME RESET \/ SESSION CHANGE detected/, 20000, m);
      await terminal(page, "kill synthnode-proto/runtime-a.js");
      await sleep(1000);
    }

    // ---- Cleanup and preservation --------------------------------------------------------
    await host.run("preserve", 60000);
    await host.run("remove", 60000);
    await host.run("list", 60000);
    results.lsAfter = (await terminal(page, "ls")).trim();
    await host.run(`report ${path.join(OUT, "host-report.json")}`);
    await page.screenshot({ path: path.join(OUT, "final.png") });
  } catch (e) {
    note(`FAILED: ${e.stack || e}`);
    results.failure = String(e);
    await page.screenshot({ path: path.join(OUT, "failure.png") }).catch(() => {});
    try { await host.run(`report ${path.join(OUT, "host-report.json")}`); } catch { /* ignore */ }
  } finally {
    await host.stop().catch(() => {});
    await browser.close();
    fs.writeFileSync(path.join(OUT, "harness-results.json"), JSON.stringify(results, null, 2));
    fs.writeFileSync(path.join(OUT, "transcript.txt"), transcript.join("\n") + "\n");
    fs.rmSync(path.join(OUT, "pairing.key"), { force: true });
    note(`evidence written to ${OUT}`);
    if (results.failure) process.exitCode = 1; // a failed experiment must not look like a pass
  }
})();
