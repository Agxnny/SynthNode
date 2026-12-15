# Owner validation procedure (Windows)

The Windows installer and the desktop application on Windows have **not** been run by the developer. The development environment is Linux without a display or Windows. The steps below cover what only a Windows machine can confirm. They take about 30 minutes. Use a **disposable save**: export your real save first (Options → Export game), or use a new browser profile or Steam save slot.

Record each result as pass or fail with a note, and attach screenshots where helpful.

## A. Install

1. Download `SynthNode-0.2.0-win-x64-setup.exe` (0.1.0 for the earlier pre-release) and its `.sha256` file from the release's assets (or, for an unreleased build, from the CI run's artifacts). Compare the installer's SHA-256 (`Get-FileHash .\SynthNode-0.1.0-win-x64-setup.exe`) with the `.sha256` file.
2. Run the installer as a normal user. **Expect:** a SmartScreen warning (the installer is unsigned) and no administrator (UAC) prompt. The install goes to `%LOCALAPPDATA%\Programs\SynthNode`, with a Start menu entry and an optional desktop icon.
3. Start SynthNode from the Start menu. **Expect:** a dark window with the setup guide (Welcome screen), no console window, and no firewall prompt (it listens on 127.0.0.1 only).
4. Check that `%LOCALAPPDATA%\SynthNode\synthnode.db` was created.

## B. Onboarding with Steam Bitburner

5. Name the desktop (or press *Generate*) and continue.
6. In Bitburner (Steam), go to Options → Remote API, set `127.0.0.1` / `12525`, set *Reconnection delay* to `5`, and Connect. **Expect:** "Remote API connected" and the environment "Steam / desktop (Electron) build".
7. Install the runtime. **Expect:** "Deployed runtime 0.2.0 to home: 14 written … verified by SHA-256", and a kernel RAM line reading 3.40 GB.
8. In the game Terminal, run `run synthnode/kernel.js`. **Expect:** a pairing code in the Terminal, and SynthNode showing the runtime waiting for pairing.
9. Paste a code with one character changed. **Expect:** refused with a message. Then paste the correct code. **Expect:** "Paired", then authenticated. Both IDs are visible on Connections and in the sidebar.
10. Continue to discovery, then *Open dashboard*.

## C. Automation

11. Press **Run**. Within about 10 s, **expect** root access on several servers, workers on several hosts (Resources → jobs), and money and hacking level updating as "live". On a fresh save, the first hack income takes several minutes (security is lowered first).
12. In the game, start one of your own scripts on a server SynthNode uses. **Expect:** Overview → RAM shows it as "Other scripts", and SynthNode never stops it.
13. Press **Pause**. **Expect:** no new workers start; running ones finish. Press **Run** again.
14. Press **Stop**. **Expect:** all `synthnode/w-*` processes end (check with `ps` on a few servers), and your own scripts keep running.

## D. Connection loss and recovery

15. With automation running, close SynthNode. **Expect:** within about 5 s, no `synthnode/w-*` processes remain in the game, while `synthnode/kernel.js` keeps running.
16. Start SynthNode again. **Expect:** automatic re-authentication, "Game state reconciled", then automation resumes (Settings → *Resume after reconnect* is on by default).
17. Settings → enable the in-game panel. **Expect:** a small "SynthNode" tail window showing both IDs, "connected", "verified" and the automation state. Close it in the game. **Expect:** automation continues.
18. Save and reload the game (or restart Steam Bitburner). **Expect:** the runtime reconnects by itself as a new instance.

## E. Update, uninstall, data

19. Run the same installer again (simulated update). **Expect:** it closes SynthNode if it is running; afterwards the pairing and settings are still there (no new pairing needed).
20. Uninstall via Settings → Apps. **Expect:** a question whether to also delete your SynthNode data, with *No* as the default. Answer *No*: the program folder is removed and `%LOCALAPPDATA%\SynthNode` remains. Reinstall, uninstall again and answer *Yes*: `%LOCALAPPDATA%\SynthNode` is removed too.
21. Search `%LOCALAPPDATA%\SynthNode` for the pairing code text. **Expect:** not found. Keys are DPAPI-encrypted in `credentials\`.

## F. Strategy (0.2.0)

Do this section before section E (uninstall).

22. Open **Strategy** with automation running on a fresh or early save. **Expect:** mode *Autonomous*, a focus with reasons (on a fresh save: money for BruteSSH.exe at $500k) and an automatic objective with a progress bar. The same appears in the Overview strategy card.
23. Choose **Directed**, primary *Hacking experience*, *Apply focus*. **Expect:** the decision appears at once in Decision history and Activity. Within a few minutes Resources → jobs show mostly "(experience)" workers. Then choose *Money generation* and expect money workers again.
24. Add objectives: *Reach hacking level* (current level + 3), *Accumulate money* (a little above your money), *Acquire program* BruteSSH.exe. **Expect:** they complete in order as the game reaches them. The program objective stays at the top as *Blocked* with the darkweb price, until you buy the program in game.
25. Automation → Modules: disable *Basic hacking*. **Expect:** no new workers. Switch modes. **Expect:** it stays disabled. Enable it again.
26. Set a minimum cash reserve and save. **Expect:** the financial policy line shows it as reserved. Nothing is ever bought.
27. Close and restart SynthNode. **Expect:** mode, focus, objectives and history are as you left them, and "Automation suspended because SynthNode Desktop closed." is in the history.
28. Resize the window to about 1024×720. **Expect:** the Strategy page scrolls without overlapping or clipped controls.

## G. Report back

Return the pass/fail list, the Windows version, and the Bitburner version and build (Steam or browser). If something fails, include the Activity page (it is selectable text) and a screenshot.
