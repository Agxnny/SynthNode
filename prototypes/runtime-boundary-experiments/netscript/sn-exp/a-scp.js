// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Agent: copy files to a host (fallback when the Remote API is not connected). Args: port, requestId, host, ...files.
/** @param {NS} ns */
export async function main(ns) {
  const [port, id, host, ...files] = ns.args;
  ns.port.write(Number(port ?? 7001), { kind: "copy", id, ok: ns.scp(files, host, "home") });
}
