#!/usr/bin/env node
// Static RAM estimate for SynthNode runtime scripts, mirroring Bitburner's rule that every
// identifier matching a Netscript function name is charged (base 1.60 GB plus each distinct
// function once, including imported modules). Costs come from the v3.0.2 inventory in
// docs/research/api-v3.0.2. This is an early-warning check only: the authoritative value is the
// game's own calculateRam (measured by SynthNode Desktop on every deployment).
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const API_DIR = path.join(here, "..", "docs", "research", "api-v3.0.2");
const BASE = 1.6;

export function loadCosts(dir = API_DIR) {
  const costs = new Map();
  for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".md"))) {
    for (const m of fs.readFileSync(path.join(dir, f), "utf8").matchAll(/^\| `ns\.([A-Za-z0-9_.]+)` \| ([0-9.]+)/gm)) {
      const leaf = m[1].split(".").pop();
      const cost = Number(m[2]);
      costs.set(leaf, Math.max(costs.get(leaf) ?? 0, cost));
    }
  }
  return costs;
}

function stripCommentsAndStrings(src) {
  return src
    .replace(/\/\*[\s\S]*?\*\//g, " ")
    .replace(/(^|[^:])\/\/.*$/gm, "$1")
    .replace(/`(?:\\[\s\S]|\$\{[^}]*\}|[^`\\])*`/g, (t) => " " + [...t.matchAll(/\$\{([^}]*)\}/g)].map((x) => x[1]).join(" ") + " ")
    .replace(/"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'/g, '""');
}

export function identifiersOf(file, seen = new Set()) {
  if (seen.has(file)) return new Set();
  seen.add(file);
  const src = fs.readFileSync(file, "utf8");
  const ids = new Set(stripCommentsAndStrings(src).match(/[A-Za-z_$][A-Za-z0-9_$]*/g) || []);
  for (const m of src.matchAll(/^\s*import\s[^;]*?from\s+"(\.[^"]+)"/gm)) {
    for (const id of identifiersOf(path.resolve(path.dirname(file), m[1]), seen)) ids.add(id);
  }
  return ids;
}

export function estimate(file, costs = loadCosts()) {
  const charged = [];
  for (const id of identifiersOf(file)) {
    const c = costs.get(id);
    if (c && c > 0) charged.push([id, c]);
  }
  charged.sort((a, b) => b[1] - a[1]);
  const total = Math.round((BASE + charged.reduce((a, [, c]) => a + c, 0)) * 100) / 100;
  return { total, charged };
}

if (process.argv[1] && fileURLToPath(import.meta.url) === path.resolve(process.argv[1])) {
  const costs = loadCosts();
  for (const f of process.argv.slice(2)) {
    const r = estimate(path.resolve(f), costs);
    console.log(`${r.total.toFixed(2)} GB  ${f}  [${r.charged.map(([n, c]) => `${n} ${c}`).join(", ")}]`);
  }
}
