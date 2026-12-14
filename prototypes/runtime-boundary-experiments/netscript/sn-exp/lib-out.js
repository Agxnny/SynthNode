// synthnode-exp:owned — result helper (zero RAM: ns.write only).
export function save(ns, name, obj) {
  ns.write(`sn-exp/results/${name}.txt`, JSON.stringify(obj), "w");
}
export function rootedHosts(ns) {
  const seen = new Set(["home"]); const queue = ["home"]; const out = [];
  while (queue.length) {
    const host = queue.shift();
    if (ns.hasRootAccess(host)) out.push(host);
    for (const next of ns.scan(host)) if (!seen.has(next)) { seen.add(next); queue.push(next); }
  }
  return out;
}
