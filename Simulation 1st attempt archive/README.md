# Simulation 1st attempt archive

Archived on 15 December 2026. **The complete runnable version is the local Git branch `codex/simulation-first-attempt`, commit `b4251c1ab022237aea73af0111bf24e4f43c1fda`.** The same checkpoint is in the history of `main`.

This folder preserves the first attempt for reading and comparison. Godot skips it and the active .NET project excludes it. The original source of shared editor files is included where the cleanup changed them. Unchanged editor code, map assets and shared inputs remain in the project. Build the checkpoint in a separate clean checkout to run the original game or experiments. The paths in historical commands refer to that checkout.

## What to read

- The [model handbook](docs/simulation/README.md) describes the economy, transport, assumptions and validation.
- The [LA optimization studies](docs/simulation/transport-optimization/README.md) include the [comparison map](docs/simulation/transport-optimization/09-la-markets.html) and the [player decision experiment](docs/simulation/transport-optimization/12-decision-response.md) with its [results](docs/simulation/transport-optimization/12-decision-response.csv).
- The [validation guide](docs/traffic/validation/README.md) and [scenario registry](docs/traffic/validation/scenarios.json) record the historical methods and review criteria. Earlier physical transport work remains on `codex/archive-traffic-diagnostics` and `archive/traffic-ctm-pre-ltm10`.
- [Source](src/Model), [tests](tests), [LA benchmarks](tools/la-preview/benchmark/README.md), [traffic studies](tools/traffic) and [design notes](thinking%20about%20cities) retain their original relative layout. See also the [original project README](Original%20README.md) and [development history](AGENTS.md#current-development-state).

## Local results and recovery

The [inventory](local-results.csv) lists 14,192 files totalling 13,232,187,078 bytes. It records each original project-relative path, byte count and SHA-256 digest. The raw files are stored **only on this machine** under `local-results/<original_path>`. They include logs, binary travel matrices, profiling runs, test outputs, screenshots and experiment workspaces. Git tracks the inventory and the published study reports. A clone alone cannot restore the raw files.

For a replay, copy only the needed inputs to their original relative locations in a disposable checkout of the checkpoint. Check the input hashes in the study first. The live maps, backups, previous-turn chains and shared LA source data remain in their normal locations outside this folder. Use copies for experiments. Historical turn reports can be viewed and rewound with the original build.
