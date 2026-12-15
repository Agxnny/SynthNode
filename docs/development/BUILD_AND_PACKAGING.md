# Building, testing and packaging

## Requirements

| Task | Needs |
|---|---|
| Desktop build and .NET tests | .NET 10 SDK (any OS) |
| Runtime tests, vector check | Node.js 22 or later |
| Windows installer | Windows, .NET 10 SDK, Inno Setup 6 |
| Live game tests | Linux or Windows with Node 22+, Playwright's Chromium, and a local Bitburner 3.0.2 build (see `tests/live/README.md`) |

End users need none of these. The installer is self-contained.

## Build and run from source

```sh
dotnet build src/desktop/SynthNode.Desktop/SynthNode.Desktop.csproj -c Release
dotnet run --project src/desktop/SynthNode.Desktop -c Release
```

The desktop stores its data in `%LOCALAPPDATA%\SynthNode` (Windows) or `~/.local/share/SynthNode` (Linux). Set `SYNTHNODE_DATA_DIR` to use another folder, for example a throwaway one while developing.

Builds contact no telemetry service. `Directory.Build.targets` disables Avalonia's build statistics. Set `DOTNET_CLI_TELEMETRY_OPTOUT=1` to opt out of the .NET SDK's own telemetry.

## Automated tests

```sh
node --test --test-concurrency=1 tests/runtime/*.test.mjs                  # runtime against a simulated NS API
dotnet test tests/dotnet/SynthNode.Tests/SynthNode.Tests.csproj            # protocol, auth, deployment, resources, …
node tools/gen-protocol-vectors.mjs | diff - tests/vectors/protocol-v1.json # vectors are current
node tools/ns-ram-estimate.mjs                                             # static RAM estimate per script
```

The RAM estimator approximates Bitburner's static RAM calculation from the 3.0.2 cost table. The game's own `calculateRam` measurement (taken on every deployment) is authoritative. One known limitation: the estimator also counts identifiers inside nested template literals, so it can over-estimate, never under-estimate.

## Windows installer

On Windows, from the repository root:

```powershell
pwsh packaging/windows/build-installer.ps1 -Version 0.1.0
```

The script:

1. Runs `dotnet publish` (Release, `win-x64`, self-contained, no debug symbols) into `artifacts/publish/win-x64`.
2. Compiles `packaging/windows/SynthNode.iss` with Inno Setup into `artifacts/installer/SynthNode-0.1.0-win-x64-setup.exe`.
3. Writes a `.sha256` file next to the installer.

Generated binaries are never committed; `artifacts/` is ignored.

**CI.** `.github/workflows/build.yml` runs on every push to `main` or a `claude/**` branch, on pull requests, and on manual dispatch:
- *Automated tests (Linux)*: Node tests, the vector check, .NET tests, and the desktop build.
- *Windows installer (unsigned)*: .NET tests on Windows (including the DPAPI path), then the installer, uploaded as the build artifact `SynthNode-0.1.0-win-x64-setup`. Download it from the workflow run's Artifacts section. Artifacts expire after the repository's retention period, 90 days by default.

**Releases.** At the owner's request, every change merged to `main` is released automatically, as a pre-release until the owner says otherwise. After *Build and test* passes on `main`, `auto-release.yml` computes the next version, builds the installer with `release.yml` and publishes `vX.Y.Z` with `SynthNode-X.Y.Z-win-x64-setup.exe` and its `.sha256` file attached. A release published by hand on GitHub still gets the installer attached by `release.yml`. The installer is unsigned. Version rules and the pre-release switch are in [RELEASES.md](RELEASES.md).

**Application version.** `build-installer.ps1` passes `-p:Version=<version>` to `dotnet publish`, so the installed application reports the release's version, and the in-app update check compares against it. A build without that property reports the `<Version>` in `Directory.Build.props`.

**Reproducibility.** The same commit, SDK feature band and package versions produce the same application files. The package versions are pinned in the `.csproj` files. Installer timestamps differ between builds.

### Installer behaviour

| Property | Value |
|---|---|
| Privileges | Per-user (`PrivilegesRequired=lowest`); no administrator prompt |
| Install folder | `%LOCALAPPDATA%\Programs\SynthNode` |
| Shortcuts | Start menu; desktop icon optional |
| Uninstall | Windows Settings → Apps, or the Start menu entry |
| User data | `%LOCALAPPDATA%\SynthNode` (settings, history, DPAPI-protected pairing keys). Never touched by install, update or uninstall. |
| Updates | Run a newer installer over the old one. The fixed `AppId` makes it an in-place update; it closes a running SynthNode first. The desktop can also find, download, SHA-256-verify and start the installer itself on request (Settings → Updates; [UPDATING.md](../user/UPDATING.md)). It matches the asset name `SynthNode-<version>-win-x64-setup.exe` and its `.sha256` file, so keep that naming. |
| Network | None needed after download. The Bitburner runtime scripts are inside the application. The optional update check contacts GitHub only when the user presses *Check for updates*. |
| Bundled | .NET 10 runtime, ASP.NET Core (Kestrel), Avalonia, SQLite; see `packaging/windows/THIRD_PARTY_NOTICES.txt` |

**Unsigned.** The prototype installer and `SynthNode.exe` are not code-signed. Windows SmartScreen shows "Windows protected your PC"; the user must choose *More info → Run anyway*. Some antivirus products may also flag unsigned installers. Verify the download against the `.sha256` file published with the CI artifact. Code signing needs a certificate and an owner decision. It is listed in the open questions.

## Linux and macOS

Everything except the installer and DPAPI is portable. The path forward:

- `dotnet publish -r linux-x64 --self-contained` (or `osx-arm64`) produces a runnable folder today. This is untested here.
- Credential storage falls back to a user-only file (0600) outside Windows. Keychain (macOS) and Secret Service (Linux) are follow-ups behind `ICredentialStore`.
- Packaging (AppImage or .deb, a signed and notarised .app) is not started.
