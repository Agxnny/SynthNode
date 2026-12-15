# SynthNode

SynthNode is a free, MIT-licensed automation platform in development for [Bitburner](https://github.com/bitburner-official/bitburner-src). It combines an external desktop application with a lightweight in-game runtime to automate gameplay, manage resources and coordinate player progression.

The desktop application handles strategy, configuration, optimisation and monitoring. The in-game runtime discovers available capabilities and executes authorised game actions through supported Netscript APIs. SynthNode adapts to available RAM, programs and progression unlocks without modifying the game client or bypassing its restrictions.

No account, subscription, AI service or mandatory hosted infrastructure is required.

## Current features

Development baseline: **0.2.0 — pre-release software**.

| System | Available functionality |
| --- | --- |
| Installation | Windows installer, guided setup, automatic game script deployment, file verification and repair through Bitburner's official Remote API. Initial runtime startup requires a terminal command. |
| Connection and security | Persistent key-based mutual authentication, configurable system IDs, automatic reauthentication and key rotation. |
| Network automation | Ordinary network discovery, legitimate root acquisition and distributed worker deployment. |
| Hacking | Basic automated hack, grow and weaken operations across rooted servers, with money, experience and balanced priorities. |
| Resource management | Per-host RAM inventory, worker allocation, resource reservations and owned-process tracking. |
| Strategic coordination | Autonomous, Directed and Manual modes, strategic focuses, measurable objectives, objective queues and module priorities. |
| Budget management | Configurable reserves, spending limits and authorisation. No automated purchasing modules yet. |
| Monitoring | Desktop dashboard, network and resource views, strategy controls, activity and decision history, optional compact in-game status panel. |
| Automation controls | Run, Pause and Stop; managed automation stops on connection loss and reconciles state before resuming. |

Some strategic focuses and objectives are tracked or displayed but cannot yet be achieved automatically. Available actions depend on game progression and resources.

## Development focus

The next gameplay development priority is expanding basic hacking into a self-tuning system:

- Adaptive target selection for money and experience.
- Target preparation, HWGW batching and overlapping batch execution.
- Multi-target operation and distributed resource optimisation.
- Performance measurement, timing calibration, automatic tuning and recovery.

Automated pre-release packaging is also being developed ([PR #9](https://github.com/Agxnny/SynthNode/pull/9)).

Subsequent development will expand economic and infrastructure automation, Hacknet, player development, programs, factions, augmentations, coding contracts and specialised game systems. See the [development roadmap](docs/development/ROADMAP.md). These are planned capabilities, not currently available features.

## Installation and compatibility

Download an available Windows installer from [Releases](https://github.com/Agxnny/SynthNode/releases) and follow the [installation guide](docs/user/INSTALL.md). Development builds are pre-release software.

SynthNode is designed to work across Bitburner distributions through a shared runtime. The integrated prototype has been tested with Bitburner 3.0.2 in a locally built browser client and, for version 0.1.0, Steam on Windows. Version 0.2.0 has live browser test results; its Windows installer was built in CI but has not yet been validated on Windows in the recorded tests. The officially hosted browser version and additional desktop platforms remain to be verified.

## Documentation

- [Architecture](docs/architecture/INTEGRATED_PROTOTYPE.md) and [strategic coordination](docs/architecture/STRATEGY.md)
- [Build and packaging](docs/development/BUILD_AND_PACKAGING.md)
- [Test results](docs/development/TEST_RESULTS.md), [RAM measurements](docs/development/RAM.md) and [known limitations](docs/development/KNOWN_ISSUES.md)
- [Development roadmap](docs/development/ROADMAP.md) and [contributing](CONTRIBUTING.md)
- [Changelog](CHANGELOG.md)

## Licence

[MIT](LICENSE). SynthNode is an independent community project and is not affiliated with the official Bitburner project.
