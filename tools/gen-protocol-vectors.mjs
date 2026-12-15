// Generates tests/vectors/protocol-v1.json from the runtime's JavaScript implementation.
// The C# tests (tests/dotnet) and the Node tests (tests/runtime/vectors.test.mjs) both check their
// implementation against this file, so the two sides cannot drift apart silently.
// The key below is a fixed, public test value; it is not a credential.
// Usage: node tools/gen-protocol-vectors.mjs > tests/vectors/protocol-v1.json
import * as c from "../src/runtime/synthnode/lib/crypto.js";

const key = new Uint8Array(32).map((_, i) => (i * 7 + 3) & 0xff);
const fields = {
  connectionId: "0123456789abcdef01234567",
  serverNonce: c.bytesToB64(new Uint8Array(32).map((_, i) => i)),
  clientNonce: c.bytesToB64(new Uint8Array(32).map((_, i) => 255 - i)),
  desktopInstallId: "a".repeat(32),
  gameInstallId: "b".repeat(32),
  instanceId: "c".repeat(32),
  keyId: await c.keyIdOf(key),
  protocol: 1,
};
const hk = await c.hmacKey(key);
const runtimeTranscript = c.transcript("synthnode/auth/runtime/v1", fields);
const desktopTranscript = c.transcript("synthnode/auth/desktop/v1", fields);
const sessionKey = await c.deriveSessionKey(key, fields);
const sk = await c.hmacKey(sessionKey);
const body = JSON.stringify({ type: "query", id: "q-1" });
const out = {
  note: "Fixed public test vectors for SynthNode protocol v1. Not credentials.",
  keyHex: c.bytesToHex(key),
  pairingCode: c.pairingCode(key),
  keyId: fields.keyId,
  fields,
  runtimeTranscript,
  runtimeMac: await c.hmacB64(hk, runtimeTranscript),
  desktopProof: await c.hmacB64(hk, desktopTranscript),
  sessionKeyHex: c.bytesToHex(sessionKey),
  frame: { direction: "d2r", seq: 1, body, mac: await c.hmacB64(sk, c.frameMacText("d2r", 1, body)) },
  base32: [
    { hex: "", text: "" },
    { hex: "66", text: "MY" },
    { hex: "666f6f626172", text: "MZXW6YTBOI" },
  ],
};
console.log(JSON.stringify(out, null, 2));
