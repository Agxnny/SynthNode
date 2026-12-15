// Checks the runtime's JavaScript crypto against the shared protocol vectors that the C# tests use too.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as c from "../../src/runtime/synthnode/lib/crypto.js";

const v = JSON.parse(readFileSync(new URL("../vectors/protocol-v1.json", import.meta.url), "utf8"));
const hexToBytes = (h) => new Uint8Array((h.match(/../g) || []).map((x) => parseInt(x, 16)));
const key = hexToBytes(v.keyHex);

test("base32 matches RFC 4648 (unpadded) and round-trips", () => {
  for (const { hex, text } of v.base32) {
    assert.equal(c.base32Encode(hexToBytes(hex)), text);
    assert.deepEqual([...c.base32Decode(text)], [...hexToBytes(hex)]);
  }
});

test("pairing code and key id match the vectors", async () => {
  assert.equal(c.pairingCode(key), v.pairingCode);
  assert.deepEqual([...c.base32Decode(v.pairingCode)], [...key]);
  assert.equal(await c.keyIdOf(key), v.keyId);
});

test("non-canonical pairing codes are refused", () => {
  const last = v.pairingCode.at(-1);
  const flipped = v.pairingCode.slice(0, -1) + (last === "A" ? "B" : "A");
  assert.equal(c.base32Decode(flipped), null);
});

test("transcript, runtime MAC, desktop proof, session key and frame MAC match the vectors", async () => {
  assert.equal(c.transcript("synthnode/auth/runtime/v1", v.fields), v.runtimeTranscript);
  const hk = await c.hmacKey(key);
  assert.equal(await c.hmacB64(hk, v.runtimeTranscript), v.runtimeMac);
  assert.equal(await c.hmacB64(hk, c.transcript("synthnode/auth/desktop/v1", v.fields)), v.desktopProof);
  const sessionKey = await c.deriveSessionKey(key, v.fields);
  assert.equal(c.bytesToHex(sessionKey), v.sessionKeyHex);
  const sk = await c.hmacKey(sessionKey);
  assert.equal(await c.hmacB64(sk, c.frameMacText(v.frame.direction, v.frame.seq, v.frame.body)), v.frame.mac);
});
