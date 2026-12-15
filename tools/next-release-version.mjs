// Computes the version of the next automatic release.
//
// Rules (documented in docs/development/RELEASES.md):
//   * Only plain release tags of the form vMAJOR.MINOR.PATCH count. Other tags are ignored.
//   * The base version is <Version> in Directory.Build.props.
//   * If the base version is higher than every release tag, the next release is the base version.
//     This is how a person starts a new minor or major line: bump Directory.Build.props.
//   * Otherwise the next release is the highest release tag with its patch number increased by one.
//
// Usage: node tools/next-release-version.mjs [path/to/Directory.Build.props] < tags.txt
// Reads one tag per line on standard input (for example from `git tag --list`) and prints the
// version without the leading "v".
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const TAG = /^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;
const VERSION = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;

export function parseVersion(text) {
  const m = VERSION.exec(text.trim());
  if (!m) throw new Error(`'${text}' is not a MAJOR.MINOR.PATCH version.`);
  return m.slice(1, 4).map(Number);
}

export function compareVersions(a, b) {
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] < b[i] ? -1 : 1;
  return 0;
}

export function releaseTags(tags) {
  const out = [];
  for (const t of tags) {
    const m = TAG.exec(t.trim());
    if (m) out.push(m.slice(1, 4).map(Number));
  }
  return out;
}

export function baseVersionFromProps(xml) {
  const m = /<Version>\s*([^<\s]+)\s*<\/Version>/.exec(xml);
  if (!m) throw new Error("Directory.Build.props has no <Version> element.");
  return parseVersion(m[1]);
}

export function nextVersion(base, tags) {
  const released = releaseTags(tags).sort(compareVersions);
  const latest = released.at(-1);
  if (!latest || compareVersions(base, latest) > 0) return base.join(".");
  return [latest[0], latest[1], latest[2] + 1].join(".");
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const props = process.argv[2] ?? new URL("../Directory.Build.props", import.meta.url);
  const base = baseVersionFromProps(readFileSync(props, "utf8"));
  const tags = readFileSync(0, "utf8").split(/\r?\n/).filter(Boolean);
  process.stdout.write(nextVersion(base, tags) + "\n");
}
