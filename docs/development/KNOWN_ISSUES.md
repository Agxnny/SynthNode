# Known defects, limitations and open questions (prototype 0.1.0)

## Not yet verified

- **Uninstaller data question.** Added after the owner's Windows validation (which passed on Windows 26H2 with Steam Bitburner; see [TEST_RESULTS.md](TEST_RESULTS.md)); not yet run on Windows.
- **Remote API reconnect.** Bitburner's *Reconnection delay* defaults to 0, so the game does not reconnect its Remote API after SynthNode restarts unless the player sets it. The setup guide recommends 5 seconds; SynthNode cannot change game settings.
- **Browser background-tab throttling.** A hidden tab can delay timers beyond the 5 s heartbeat timeout. The expected result is a fail-closed stop followed by automatic recovery. This has not been measured.

## Known limitations

1. **Simple early-game targeting.** On a fresh save the planner targets `foodnstuff`, the best money-to-security server within half the player's level. While it is being prepared, a quarter of capacity hacks it anyway, so income starts within minutes (2 and 7 minutes in two measured runs, see [TEST_RESULTS.md](TEST_RESULTS.md)). A target choice that accounts for preparation time is a candidate improvement.
2. **Basic strategy only.** There is no HWGW batching, no timing alignment, and no Formulas.exe use (out of scope).
3. **One game at a time.** A second runtime is refused while one is active (close code 4009).
4. **The in-game panel** is a tail window. It is restarted automatically only after a refused start (not enough RAM). If the player kills it, it stays closed until the runtime restarts or the setting is toggled.
5. **Credential storage outside Windows** is a user-only file (0600), not the OS keychain.
6. **The third-party notices** file is a summary; full licence texts must be bundled before a public release.
7. **The installer is unsigned** (SmartScreen warning).
8. **The static RAM estimator** (developer tool) over-counts identifiers inside nested template literals. The game measurement is authoritative.
9. **Income figures** count only money from SynthNode's own hack results (60 s window), not other income.
10. **Ports** 12525 and 12526 are fixed in the UI. They can be overridden with `SYNTHNODE_REMOTE_API_PORT` and `SYNTHNODE_RUNTIME_PORT` (advanced or development use).

## Open questions for the owner

1. Accept decision 0004 (runtime model) and decision 0002 (dual channel)?
2. Code signing: obtain a certificate, or document unsigned builds for the prototype phase?
3. Publish the CI installer as a GitHub pre-release? This needs the owner's approval; nothing has been published.
4. Avalonia 11.3 (chosen) or a move to 12.x before further UI work?
5. Should SynthNode later offer an opt-in to add the kernel to autoexec after a reset? The specification forbids changing it without permission; currently it never does.
6. Should the early-game target choice account for preparation time (see limitation 1)?
