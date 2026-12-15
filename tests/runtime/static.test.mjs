// Static checks on the runtime artifacts: manifest completeness and estimated RAM per script.
// Estimates are early warnings; live calculateRam values are authoritative (docs/development/RAM.md).
import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { estimate, loadCosts } from "../../tools/ns-ram-estimate.mjs";
import { SCRIPTS } from "../../src/runtime/synthnode/lib/protocol.js";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../src/runtime");
const manifest = JSON.parse(fs.readFileSync(path.join(root, "manifest.json"), "utf8"));
const costs = loadCosts();

function walk(dir) {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? walk(path.join(dir, e.name)) : [path.join(dir, e.name)]));
}

test("every runtime file is listed in the manifest and vice versa", () => {
  const onDisk = walk(path.join(root, "synthnode")).map((f) => path.relative(root, f).split(path.sep).join("/")).sort();
  const listed = manifest.files.map((f) => f.path).sort();
  assert.deepEqual(listed, onDisk);
});

test("allowlisted script ids map to manifest entries deployable to every rooted host", () => {
  for (const [id, def] of Object.entries(SCRIPTS)) {
    const entry = manifest.files.find((f) => f.path === def.file);
    assert.ok(entry, `${id} missing from manifest`);
    assert.equal(entry.scriptId, id);
    assert.equal(entry.scope, "all");
  }
});

test("estimated RAM matches the manifest budget for every executable", () => {
  for (const f of manifest.files.filter((x) => x.expectedRam !== undefined)) {
    const r = estimate(path.join(root, f.path), costs);
    assert.equal(r.total, f.expectedRam, `${f.path}: estimate ${r.total} GB [${r.charged.map((c) => c.join(" ")).join(", ")}]`);
  }
});

test("kernel references only exec and kill among chargeable functions (owner budget ~3.40 GB)", () => {
  const r = estimate(path.join(root, "synthnode/kernel.js"), costs);
  assert.deepEqual(r.charged.map(([n]) => n).sort(), ["exec", "kill"]);
  assert.equal(r.total, 3.4);
});

test("runtime files carry the SynthNode artifact marker and contain no eval or dynamic code", () => {
  for (const f of manifest.files) {
    const src = fs.readFileSync(path.join(root, f.path), "utf8");
    assert.match(src.split("\n")[0], /^\/\/ synthnode:artifact/, f.path);
    assert.doesNotMatch(src, /\beval\s*\(|new Function\s*\(|import\s*\(/, f.path);
  }
});
