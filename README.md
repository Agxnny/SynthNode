# SynthNode

**Human-directed. AI-developed. Autonomous by design.**

SynthNode is a planned free, open-source automation platform for the programming game Bitburner. Its goal is to make sophisticated automation accessible to beginners and experienced players alike.

## Status
**0.2.0: strategic intelligence and coordination** (on a pull request, under owner review, not released). SynthNode now decides what to pursue: Autonomous, Directed or Manual control, a strategic focus (money, hacking experience or balanced), measurable objectives with an ordered queue, module controls, financial reserves, and an explained decision history. See [STRATEGY.md](docs/architecture/STRATEGY.md), [decision 0005](docs/decisions/0005-strategic-coordination.md) and the [0.2.0 completion report](docs/development/COMPLETION_REPORT_0.2.0.md).

**Integrated prototype 0.1.0** (pre-release). It covers the full path: install the Windows desktop application → it deploys its own Bitburner runtime through the official Remote API → one `run synthnode/kernel.js` in the game → key-based pairing → basic autonomous hacking across rooted servers, with Run/Pause/Stop and fail-closed behaviour on disconnect.

Tested live on the Bitburner 3.0.2 browser build. The Windows installer is built in CI and awaits owner validation on Windows ([procedure](docs/development/OWNER_VALIDATION.md)).

- Install and first steps: [docs/user/INSTALL.md](docs/user/INSTALL.md)
- How it works: [integrated prototype architecture](docs/architecture/INTEGRATED_PROTOTYPE.md), [protocol](docs/architecture/PROTOCOL.md), [decision 0004](docs/decisions/0004-integrated-prototype-runtime-model.md)
- Building, tests, installer: [BUILD_AND_PACKAGING.md](docs/development/BUILD_AND_PACKAGING.md)
- Measurements and results: [RAM.md](docs/development/RAM.md), [TEST_RESULTS.md](docs/development/TEST_RESULTS.md), [COMPLETION_REPORT.md](docs/development/COMPLETION_REPORT.md), [KNOWN_ISSUES.md](docs/development/KNOWN_ISSUES.md)

## Vision
A self-expanding in-game runtime discovers capabilities and available RAM, executes game actions and communicates with a desktop application that performs strategic planning and computationally intensive work. An Android companion is planned for monitoring and limited remote control.

Local operation will require no account, subscription, AI API key or hosted service. All official components are intended to be free and open source. Optional remote connectivity should be self-hostable; a public hosted relay is not promised.

Users should be able to monitor, learn, configure or automate at their preferred level. Automation remains under user control.

## Development
The project owner directs requirements and acceptance. ChatGPT supports architecture, research and specifications; Claude implements and tests software. AI is a development tool, not a required runtime dependency.

See [architecture](docs/architecture/OVERVIEW.md), [roadmap](docs/development/ROADMAP.md), [workflow](docs/development/WORKFLOW.md) and [contributing](CONTRIBUTING.md).

SynthNode is an independent community project, not an official Bitburner product.

## License
MIT; see [LICENSE](LICENSE).
