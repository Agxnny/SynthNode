# Releases

Every change merged to `main` produces a GitHub release automatically. The owner requested this on 2026-12-15. Until the owner says otherwise, every automatic release is a **pre-release**.

## How a release is made

`.github/workflows/auto-release.yml` runs after the *Build and test* workflow finishes successfully for a push to `main`. It can also be started by hand from the Actions tab (*Automatic release → Run workflow*).

1. **Version.** It computes the next version (rules below). If the commit is already part of a release (it carries a release tag, or a released commit already contains it because builds finished out of order), it stops.
2. **Draft.** It creates a draft release `vX.Y.Z` targeting the commit, titled `SynthNode X.Y.Z`, with a short note and GitHub's generated list of merged pull requests since the previous release.
3. **Installer.** It calls `release.yml`, which runs the desktop tests on Windows, builds the unsigned installer with that version, and attaches `SynthNode-X.Y.Z-win-x64-setup.exe` and its `.sha256` file to the draft.
4. **Publish.** It publishes the draft. Publishing creates the tag on the commit.

A failure in any step leaves at most a draft, which only people with write access can see. Nothing half-built is published. To retry, delete the leftover draft and re-run the workflow. The workflow refuses to continue while a release or draft with the same tag exists.

Only one automatic release runs at a time. If several changes are merged while a release is running, GitHub keeps only the newest waiting run. That run's release then covers all of those changes, and its notes list all of their pull requests.

Releasing by hand still works. When a person publishes a release from the GitHub web page, `release.yml` builds and attaches the installer as before.

## Version rules

Versions follow `MAJOR.MINOR.PATCH`, and tags are `vMAJOR.MINOR.PATCH`. `tools/next-release-version.mjs` applies these rules, and `tests/tools/next-release-version.test.mjs` tests them:

- The **base version** is `<Version>` in `Directory.Build.props` (0.2.0 today).
- If the base version is higher than every existing release tag, the next release uses the base version.
- Otherwise the next release is the highest release tag with its patch number increased by one. After `v0.2.0`, the next merges become `v0.2.1`, `v0.2.2`, and so on.
- Only plain tags such as `v0.2.1` count. Tags with a suffix (`v0.3.0-rc.1`) or any other name are ignored.

To start a new line such as 0.3.0, raise `<Version>` (and `<InformationalVersion>`) in `Directory.Build.props` in the pull request that completes it. The merge of that pull request is released as `v0.3.0`, and later merges continue with `v0.3.1`. Also update the default version in `packaging/windows/build-installer.ps1` and `packaging/windows/SynthNode.iss`, and the artifact name in `build.yml`, as for 0.2.0.

The release version is passed to the installer build, so the installer file name, the installer's version and the desktop assembly version all match the tag. The Bitburner runtime keeps its own `runtimeVersion` in `src/runtime/manifest.json`. That version describes the in-game scripts and protocol compatibility, and it changes only when the runtime changes.

## Pre-release or full release

Automatic releases are pre-releases unless the repository variable `AUTO_RELEASE_PRERELEASE` is set to `false` (*Settings → Secrets and variables → Actions → Variables*). With any other value, or with no variable, they are pre-releases. A pre-release is never marked as the repository's latest release.

Switching to full releases is the owner's decision. An existing pre-release can also be promoted by hand by editing it on GitHub and clearing *Set as a pre-release*.

## Permissions

The workflow uses the repository's built-in `GITHUB_TOKEN` with `contents: write` only in the jobs that create, upload to or publish a release. No personal token or other secret is needed. Releases created with `GITHUB_TOKEN` do not start other workflows, so `release.yml` is called directly rather than through its `release: published` trigger, and it does not run twice.
