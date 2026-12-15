// synthnode:artifact — SynthNode runtime library. Deployed and verified by SynthNode Desktop.
//
// Encoding and cryptography helpers built on the Web Crypto API (HMAC-SHA256, HKDF-SHA256,
// SHA-256). No custom primitives. This module references no Netscript functions (0 GB).
//
// RAM NOTE: Bitburner charges RAM for any identifier that matches a Netscript function name, even
// on unrelated objects. Do not introduce identifiers such as connect, exec, kill, scan, ps, run,
// hack, grow, weaken, share, probe or attempt in runtime modules.

const B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

export function bytesToB64(bytes) {
  let s = "";
  for (let i = 0; i < bytes.length; i++) s += String.fromCharCode(bytes[i]);
  return btoa(s);
}

export function b64ToBytes(text) {
  const s = atob(text);
  const out = new Uint8Array(s.length);
  for (let i = 0; i < s.length; i++) out[i] = s.charCodeAt(i);
  return out;
}

export function bytesToHex(bytes) {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
}

export function randomBytes(count) {
  const out = new Uint8Array(count);
  crypto.getRandomValues(out);
  return out;
}

export function randomHex(count) {
  return bytesToHex(randomBytes(count));
}

/** RFC 4648 base32 without padding. */
export function base32Encode(bytes) {
  let bits = 0;
  let value = 0;
  let out = "";
  for (let i = 0; i < bytes.length; i++) {
    value = (value << 8) | bytes[i];
    bits += 8;
    while (bits >= 5) {
      out += B32[(value >>> (bits - 5)) & 31];
      bits -= 5;
    }
  }
  if (bits > 0) out += B32[(value << (5 - bits)) & 31];
  return out;
}

/** Decode base32 (case-insensitive, dashes and spaces ignored). Returns null when invalid. */
export function base32Decode(text) {
  const clean = String(text).toUpperCase().replace(/[\s-]/g, "");
  let bits = 0;
  let value = 0;
  const out = [];
  for (const ch of clean) {
    const v = B32.indexOf(ch);
    if (v < 0) return null;
    value = ((value << 5) | v) & 0xffff;
    bits += 5;
    if (bits >= 8) {
      out.push((value >>> (bits - 8)) & 255);
      bits -= 8;
    }
  }
  if (bits > 0 && (value & ((1 << bits) - 1)) !== 0) return null; // canonical encoding only
  return new Uint8Array(out);
}

/** Human-copyable pairing code: base32 of the 32-byte key in groups of four. */
export function pairingCode(keyBytes) {
  return base32Encode(keyBytes).match(/.{1,4}/g).join("-");
}

export async function sha256Hex(bytes) {
  return bytesToHex(new Uint8Array(await crypto.subtle.digest("SHA-256", bytes)));
}

/** Public key identifier: first 8 bytes of SHA-256("synthnode/key-id/v1" || key), hex. */
export async function keyIdOf(keyBytes) {
  const label = new TextEncoder().encode("synthnode/key-id/v1");
  const buf = new Uint8Array(label.length + keyBytes.length);
  buf.set(label, 0);
  buf.set(keyBytes, label.length);
  return (await sha256Hex(buf)).slice(0, 16);
}

export async function hmacKey(rawBytes) {
  return crypto.subtle.importKey("raw", rawBytes, { name: "HMAC", hash: "SHA-256" }, false, ["sign", "verify"]);
}

export async function hmacB64(cryptoKey, text) {
  const mac = await crypto.subtle.sign("HMAC", cryptoKey, new TextEncoder().encode(text));
  return bytesToB64(new Uint8Array(mac));
}

/** Constant-time comparison of two strings of equal length. */
export function safeEqual(a, b) {
  if (typeof a !== "string" || typeof b !== "string" || a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

/** HKDF-SHA256 (RFC 5869) through Web Crypto; returns raw bytes. */
export async function hkdf(ikmBytes, saltBytes, infoText, length = 32) {
  const base = await crypto.subtle.importKey("raw", ikmBytes, "HKDF", false, ["deriveBits"]);
  const bitsOut = await crypto.subtle.deriveBits(
    { name: "HKDF", hash: "SHA-256", salt: saltBytes, info: new TextEncoder().encode(infoText) },
    base,
    length * 8,
  );
  return new Uint8Array(bitsOut);
}

/** Authentication transcript. Must match SynthNode.Protocol.Auth.Transcript exactly. */
export function transcript(label, f) {
  return [
    label,
    f.connectionId,
    f.serverNonce,
    f.clientNonce,
    f.desktopInstallId,
    f.gameInstallId,
    f.instanceId,
    f.keyId,
    String(f.protocol),
  ].join("\n");
}

/** Session key derivation. Must match SynthNode.Protocol.Auth.SessionKeys exactly. */
export async function deriveSessionKey(pairingKeyBytes, f) {
  const salt = new Uint8Array([...b64ToBytes(f.serverNonce), ...b64ToBytes(f.clientNonce)]);
  const info = ["synthnode/session/v1", f.connectionId, f.desktopInstallId, f.gameInstallId, f.instanceId].join("\n");
  return hkdf(pairingKeyBytes, salt, info, 32);
}

/** Text covered by a frame MAC: direction, sequence and the exact body string. */
export function frameMacText(direction, seq, body) {
  return `${direction}\n${seq}\n${body}`;
}
