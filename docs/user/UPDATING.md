# Updating SynthNode

SynthNode can check for a newer version and install it from inside the app. It never checks on its own: nothing leaves your computer until you press **Check for updates**.

## Check and install

1. Press **Check for updates** at the bottom of the sidebar, or open **Settings → Updates**.
2. SynthNode asks GitHub for the project's releases and tells you whether a newer version exists. The status bar then shows "Update x.y.z available".
3. Press **Download and verify**. SynthNode downloads the installer and checks it against the SHA-256 checksum file published with the same release. A download that does not match is deleted.
4. Press **Install and restart**. SynthNode checks the file once more, starts the installer and closes itself. Follow the installer. It updates SynthNode in place and can start it again at the end.

Your settings, activity history and pairing keys in `%LOCALAPPDATA%\SynthNode` are kept. You do not need to pair the game again.

If automation is running, closing SynthNode works exactly as it always does: the game runtime stops SynthNode's workers within a few seconds and waits. When the new version starts, the runtime reconnects by itself, and automation resumes if *Resume automation after a reconnect* is on. If your game's Remote API *Reconnection delay* is 0, press *Connect* in the game again.

## Pre-releases and stable releases

**Offer** in Settings → Updates chooses what counts as an update:

- **Pre-releases and releases** (default). Every SynthNode release is currently a pre-release, so this is the setting that finds updates today.
- **Stable releases only.** Ignores releases that are marked as pre-releases. Until a stable release exists, this reports that none is published.

## Windows SmartScreen and antivirus

The installer is not code-signed. Windows may show "Windows protected your PC" when it starts. Choose **More info → Run anyway**. Some antivirus programs may also warn about unsigned installers. Because SynthNode downloads the file itself, Windows often does not show SmartScreen at all; the checksum check described above is what SynthNode relies on instead.

## What is contacted, and what is checked

- Only `api.github.com` (the release list), `github.com` and GitHub's download hosts (`objects.githubusercontent.com`, `release-assets.githubusercontent.com`), over HTTPS. Every redirect is checked against this list.
- No account, token, user name, machine name or SynthNode identifier is sent. The request identifies itself only as `SynthNode-Desktop/<version>`.
- The installer must be named `SynthNode-<version>-win-x64-setup.exe` and come from this project's own release. Its size must match the release and its SHA-256 must match the release's `.sha256` file and, when GitHub provides one, GitHub's own digest for the file.
- The download is kept in `%LOCALAPPDATA%\SynthNode\updates` and replaced by the next one.

**Limit.** The checksum comes from the same GitHub release as the installer. It detects corrupted or altered downloads. It cannot detect a release that was itself published by someone who took over the project's GitHub account or build. Code signing would close that gap and needs an owner decision.

## When the check fails

| Message | Meaning |
|---|---|
| Could not reach GitHub | No internet connection, or a firewall or proxy blocks GitHub. SynthNode itself keeps working. |
| GitHub's limit for update checks was reached | GitHub allows 60 anonymous checks per hour per network. Try again after the time shown. |
| No SynthNode release with a Windows installer is published yet | Every release found is missing its installer or checksum file, or (stable) none is stable. |
| The downloaded installer does not match | The file was corrupted or altered in transit. It was deleted. Try again; report it if it repeats. |

On Linux and macOS SynthNode can check for updates and open the release page, but it does not install them; there is no installer for those systems yet.

You can always update by hand instead: download the installer and its `.sha256` file from the [releases page](https://github.com/Agxnny/SynthNode/releases) and run it over the installed version.
