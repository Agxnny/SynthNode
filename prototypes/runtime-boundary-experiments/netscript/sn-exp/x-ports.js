// synthnode-exp:owned — runtime boundary experiment driver. Not production code. Writes results to sn-exp/results/.
// E5: Netscript port semantics (capacity, eviction, tryWrite, nextWrite wake race, structured clone).
import { save } from "./lib-out.js";
/** @param {NS} ns */
export async function main(ns) {
  const P = 7100; const h = ns.port.getHandle(P); h.clear(); const r = {};
  const evicted = [];
  for (let i = 0; i < 60; i++) { const e = h.write(i); if (e !== null) evicted.push(e); }
  r.evictedCount = evicted.length; r.firstEvicted = evicted[0]; r.firstRemaining = h.peek(); r.isFull = h.isFull();
  r.tryWriteWhenFull = h.tryWrite("x");
  h.clear();
  h.write("pending-before-wait");
  r.nextWriteWithDataPresent = await Promise.race([h.nextWrite().then(() => "resolved"), ns.asleep(200).then(() => "still pending after 200 ms")]);
  const waiter = h.nextWrite().then(() => "resolved");
  ns.port.write(P, "new");
  r.nextWriteAfterNewWrite = await Promise.race([waiter, ns.asleep(200).then(() => "still pending after 200 ms")]);
  h.clear();
  h.write({ m: new Map([[1, 3]]), n: Infinity, big: 2n ** 70n });
  const back = h.read();
  r.structuredClone = { mapPreserved: back.m instanceof Map, infinityPreserved: back.n === Infinity, bigintPreserved: typeof back.big === "bigint" };
  try { h.write(() => 1); r.functionWrite = "accepted"; } catch (e) { r.functionWrite = "rejected: " + String(e).slice(0, 80); }
  r.readEmpty = h.read();
  save(ns, "ports", r);
}
