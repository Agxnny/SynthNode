// synthnode:artifact — SynthNode persistent runtime kernel. Deployed and verified by SynthNode Desktop.
//
// Start from the Terminal on home:  run synthnode/kernel.js
// Options: --new-key (replace the pairing key), --show-code (print the pairing code and exit),
//          --system-id <name> (set this game's display system ID).
import { kernelMain } from "./lib/kernel-core.js";

/** @param {NS} ns */
export async function main(ns) {
  await kernelMain(ns);
}
