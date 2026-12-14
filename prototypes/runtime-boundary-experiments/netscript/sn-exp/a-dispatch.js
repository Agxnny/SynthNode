// synthnode-exp:owned — runtime boundary experiment. Not production code.
// Agent: transient remote dispatcher (exec only). Args: port, requestId, planJson.
/** @param {NS} ns */
export async function main(ns) {
  const [port, id, planJson] = ns.args; const plan = JSON.parse(planJson); const launched = [];
  for (const job of plan) launched.push({ job: job.job, host: job.host, pid: ns.exec(job.file, job.host, { threads: job.threads, temporary: true }, ...job.args) });
  ns.port.write(Number(port ?? 7001), { kind: "dispatch", id, launched });
}
