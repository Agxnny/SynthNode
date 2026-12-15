# Installing and setting up SynthNode (0.2.0)

SynthNode runs on your computer and plays Bitburner's hacking game for you through a small script inside the game. It needs no account and no internet connection after download, and it costs nothing.

> This is an early prototype. It runs basic hacking only. Keep a backup of your save (Options → Export game) before trying it on a save you care about.

## 1. Install

1. Download `SynthNode-0.2.0-win-x64-setup.exe` (and its `.sha256` file) from the project's build artifacts or release page.
2. Run it. Windows may say "Windows protected your PC", because the prototype is not code-signed. Choose **More info → Run anyway**.
3. Follow the installer. It installs for your user only and does not ask for administrator rights.
4. Start **SynthNode** from the Start menu.

To uninstall, use Windows Settings → Apps → SynthNode. The uninstaller asks whether to also delete your data (pairing keys, settings and history in `%LOCALAPPDATA%\SynthNode`). The default is to keep it, so a reinstall stays paired. You can also delete that folder by hand later. Your Bitburner save is not affected either way.

## 2. First start

The setup guide walks you through seven screens:

1. **Welcome.**
2. **Name this desktop.** Type a name such as `MAIN-PC`, or press *Generate*. It is only a label.
3. **Connect the Remote API.** In Bitburner, open *Options → Remote API*, enter hostname `127.0.0.1` and port `12525`, and press *Connect*. SynthNode shows "Remote API connected" and whether you use the Steam or the browser version. Also set *Reconnection delay* on that page to `5`. Its default of `0` means the game never reconnects by itself, so after SynthNode restarts you would have to press *Connect* again.
4. **Install the runtime.** SynthNode checks your home computer for an existing installation and offers *Install*, *Repair* or *Update*. It copies its scripts into the `synthnode/` folder and checks each one. Your own scripts are never changed or deleted. If a file in `synthnode/` was not created by SynthNode, SynthNode stops and asks before replacing it.
5. **Start the runtime.** In the game's Terminal, type the command shown, `run synthnode/kernel.js`. SynthNode cannot start scripts in the game by itself; this one command is the only one you type.
6. **Pair.** The runtime prints a pairing code in the Terminal (13 groups of four letters and digits). Copy it into SynthNode and press *Pair*. You do this once per game. Lost the code? Run `run synthnode/kernel.js --show-code`.
7. **Discover.** SynthNode looks at your game: BitNode, programs, servers and RAM. Press *Open dashboard*.

## 3. Using it

- **Run** starts automation: SynthNode gains root on servers it can, copies small worker scripts to them, and hacks the best target it can reach. On a brand-new save it first lowers the target's security, which takes several minutes before money arrives.
- **Pause** starts nothing new; running workers finish their current operation.
- **Stop** ends every SynthNode worker at once. Your own scripts keep running.
- The status bar shows the connection, authentication and automation state. Values marked *stale* are the last ones seen; *unavailable* means SynthNode has no data yet.
- **Strategy** decides what automation pursues. In *Autonomous* mode (the default) SynthNode picks the focus itself, for example money for the next port opener, and explains why. In *Directed* mode you choose a focus (money, hacking experience, balanced) or build an objective queue such as "reach hacking level 100, then $10m". In *Manual* mode you set a fixed emphasis. Objectives are checked against the game; ones SynthNode cannot achieve (buying programs, augmentations) are shown as blocked with the reason. A focus change applies to new operations; workers already running finish first, which can take a few minutes early in a game.
- **Automation › Modules** lets you switch root management or basic hacking off and set their priority. SynthNode never switches a module back on by itself.
- Strategy settings, objectives and history belong to the game you connected. Another save or installation gets its own.
- Settings has an optional in-game status panel (1.6 GB of home RAM) and the home RAM SynthNode leaves free for you (4 GB by default).

## 4. When something happens

| Situation | What SynthNode does |
|---|---|
| You close SynthNode or the connection drops | The game runtime stops all SynthNode workers within about 5 seconds and waits. Nothing runs unattended. |
| You restart SynthNode | The runtime reconnects automatically. SynthNode checks the game state and resumes if it was running. The Remote API reconnects by itself only if its *Reconnection delay* is above 0; otherwise press *Connect* in the game. |
| You reload the game | The game restarts the runtime; it reconnects by itself. |
| You install augmentations or start a new BitNode | Run `run synthnode/kernel.js` again after the reset. SynthNode never changes your autoexec setting. |
| A pairing code leaked, or you want a new one | Run `run synthnode/kernel.js --new-key` in the game and enter the new code in Connections. |

## 5. Security notes

- SynthNode only listens on your own computer (127.0.0.1).
- The pairing key is stored in the game file `synthnode/credential.txt`. Other scripts in your game can read it, and it is included when you export your save. Do not share exported saves with people you don't trust, or run `--new-key` afterwards.
- On the desktop, the key is encrypted for your Windows user (DPAPI) and never written to logs.
- SynthNode contacts the internet only when you press *Check for updates*, and then only GitHub. See [UPDATING.md](UPDATING.md).

## 6. Updating

Press **Check for updates** at the bottom of the sidebar (or Settings → Updates). If a newer version exists, SynthNode downloads it, checks its SHA-256 checksum and runs the installer for you. Your data and pairing are kept. Details, including SmartScreen and the pre-release setting, are in [UPDATING.md](UPDATING.md).
