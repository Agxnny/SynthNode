// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Worker: combined hack/grow/weaken selected by role. Static cost includes all three (2.00 GB);
// launched with RunOptions.ramOverride matching the single role actually called. Args: role, target, port, jobId.
/** @param {NS} ns */
export async function main(ns) {
  const [role, target, port, job] = ns.args; let v;
  if (role === "h") v = await ns.hack(target);
  else if (role === "g") v = await ns.grow(target);
  else v = await ns.weaken(target);
  ns.port.write(port, { kind: "hgw", role, job, v, ram: ns.self().ramUsage });
}
