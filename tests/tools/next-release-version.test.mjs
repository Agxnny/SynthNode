// Tests for the automatic release version rules. Run: node --test tests/tools
import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { nextVersion, baseVersionFromProps, parseVersion, releaseTags } from "../../tools/next-release-version.mjs";

test("with no release tags the base version is used", () => {
  assert.equal(nextVersion([0, 2, 0], []), "0.2.0");
  assert.equal(nextVersion([0, 2, 0], ["not-a-release", "v1.0.0-rc.1"]), "0.2.0");
});

test("the patch number increases after the highest release tag", () => {
  assert.equal(nextVersion([0, 2, 0], ["v0.1.0", "v0.2.0"]), "0.2.1");
  assert.equal(nextVersion([0, 2, 0], ["v0.2.0", "v0.2.9", "v0.2.10", "v0.1.0"]), "0.2.11");
});

test("tag order on input does not matter", () => {
  assert.equal(nextVersion([0, 2, 0], ["v0.2.3", "v0.1.0", "v0.2.1"]), "0.2.4");
});

test("a higher base version starts a new line", () => {
  assert.equal(nextVersion([0, 3, 0], ["v0.1.0", "v0.2.0", "v0.2.7"]), "0.3.0");
  assert.equal(nextVersion([1, 0, 0], ["v0.9.4"]), "1.0.0");
});

test("a base version equal to or below the latest tag continues the patch series", () => {
  assert.equal(nextVersion([0, 2, 0], ["v0.3.1"]), "0.3.2");
  assert.equal(nextVersion([0, 3, 1], ["v0.3.1"]), "0.3.2");
});

test("only plain vMAJOR.MINOR.PATCH tags count", () => {
  assert.deepEqual(releaseTags(["v0.2.0", "0.9.0", "v0.9.0-pre", "v01.0.0", "release-1", " v0.2.1 "]), [[0, 2, 0], [0, 2, 1]]);
});

test("the base version is read from Directory.Build.props", () => {
  assert.deepEqual(baseVersionFromProps("<Project><PropertyGroup><Version>0.2.0</Version><InformationalVersion>0.2.0-prototype</InformationalVersion></PropertyGroup></Project>"), [0, 2, 0]);
  assert.throws(() => baseVersionFromProps("<Project></Project>"), /no <Version>/);
  assert.throws(() => baseVersionFromProps("<Version>0.2</Version>"), /not a MAJOR.MINOR.PATCH/);
  assert.throws(() => parseVersion("0.2.0-pre"), /not a MAJOR.MINOR.PATCH/);
});

test("the command line reads tags on standard input", () => {
  const dir = mkdtempSync(join(tmpdir(), "synthnode-version-"));
  const props = join(dir, "Directory.Build.props");
  writeFileSync(props, "<Project><PropertyGroup><Version>0.2.0</Version></PropertyGroup></Project>");
  const script = fileURLToPath(new URL("../../tools/next-release-version.mjs", import.meta.url));
  const out = execFileSync(process.execPath, [script, props], { input: "v0.1.0\nv0.2.0\n" }).toString();
  assert.equal(out, "0.2.1\n");
});

test("the repository's own Directory.Build.props parses", () => {
  const script = fileURLToPath(new URL("../../tools/next-release-version.mjs", import.meta.url));
  const out = execFileSync(process.execPath, [script], { input: "" }).toString();
  assert.match(out, /^\d+\.\d+\.\d+\n$/);
});
