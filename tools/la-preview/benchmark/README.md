# Los Angeles 2019 turn benchmark

[GP-188 player decisions](../../../docs/simulation/transport-optimization/12-decision-response.md#reproduce) pairs `--intervention=baseline`, `--intervention=bypass` and `--intervention=jobs` on both LA crops and both grids. Run `decision_response.py` to check the twelve logs and export changes against the matching baselines.

[GP-187 resolution comparison](../../../docs/simulation/transport-optimization/11-resolution-comparison.md#reproduce) uses `--preview --la-routing-market-opening` to capture first prices on 513 markets. Then use `--preview --la-routing-market-review` with the local GP-180 and GP-183 detailed inputs to compare costs on the same assigned pairs. Both commands stop before feedback.

[GP-186 finer LA markets](../../../docs/simulation/transport-optimization/10-finer-markets.md#reproduce) uses `--macro=8 --macro-split=170000` for the 513-market turn. Use 200000 for the 459-market run. Both use the full feedback limit and include the in-memory commit. Add `--macro-map` and then run `python tools/la-preview/benchmark/market_map.py --split 170000` or the matching 200000 command to update that layer.

[LA market map](../../../docs/simulation/transport-optimization/09-la-markets.html) · Add `--macro-map` to the four-update 128-sweep coarse preview to export the market footprints and assignments. The exporter collects the ordinary boundaries separately after timing. Run `python tools/la-preview/benchmark/market_map.py` from the project root to validate both partitions and refresh the self-contained page using the saved terrain and local atlas labels. See the [commands](../../../docs/simulation/transport-optimization/09-coarse-markets.md#reproduce).

Use `--macro-128` alongside `--macro=16` to repeat the coarse market experiment with the earlier GP-183 supply setting.

[GP-185 coarse markets](../../../docs/simulation/transport-optimization/09-coarse-markets.md#reproduce) runs a disposable Next turn with `--macro=16`. Supported widths are 2, 4, 8, 16 and 32 blocks. Width 0 keeps the ordinary adaptive grid with the same experimental 16-sweep handoff. Add `--preview` to skip the in-memory commit or `--macro-rounds=4` for a short forecast with independent final review. All use the developing fractional spillback turn and live shopping.

[GP-184 boulevard sections](../../../docs/simulation/transport-optimization/08b2-boulevard-sections.md#reproduce) pairs `--preview --la-routing-sections` with the GP-183 detailed control on the same opening, using 128 sweeps and local resets throughout. The two districts add `--district` or `--suburban`. Use `--la-routing-sections-repeat` for two LA pairs in opposite order and `--la-routing-sections-review` for the separate LA travel audit.

[GP-183 early supply reconciliation](../../../docs/simulation/transport-optimization/08b1-early-reconciliation.md#reproduce) uses `--preview --supply-at=384` to capture the GP-182 LA grant stream. Replay `--supply-at=128` and `--supply-at=64` against that stream. Add `--supply-local` to reset only discovered search entries. Use `--la-routing-supply-review` separately to price the same assigned work and shopping rows. District runs need `--fingerprint` and execute the entire live preview.

[GP-182 supply, route sharing and recurring work](../../../docs/simulation/transport-optimization/08a-workload.md#run-locally) uses a frozen LA movement replay and full live district previews. Run the paired controls before publishing summaries or refreshing the interactive workload map.

[GP-181 on quadtree simulation](../../../docs/simulation/transport-optimization/08-quadtree-simulation.md) uses `--preview --la-routing-areas` with the GP-180 price checkpoint to compare six transport partitions. It stops before the travel matrices and counts explicit roads under alternative refinement rules.

[GP-180 on combined LA routing](../../../docs/simulation/transport-optimization/07-combined-routing.md) pairs `--transfer-work` and `--joint-response`. The separate opening, price and sample commands compare four routing configurations on the same congested LA inputs. Follow the documented order and verify each intermediate digest.

[GP-179 on selective route updates](../../../docs/simulation/transport-optimization/06-route-updates.md) adds `--route-changes` for the suffix cache or `--joint-response` for a single price and response pass to `--preview --fingerprint` with `--district` or `--suburban`. Compare with the same command without the study flag. Both experiments retain the detailed routes and enable a ten-minute cancellation guard.

[GP-178 on shopping reach](../../../docs/simulation/transport-optimization/05-shopping-reach.md) uses `--preview --shopping-reach` to measure the unrestricted LA opening and replay store allocation at fixed prices. Add `--suburban --fingerprint` or `--district --fingerprint` for the final district allocation. The time bands only affect diagnostic copies. The ten-minute guard covers the diagnostic work.

[GP-177 on selective transport areas](../../../docs/simulation/transport-optimization/04-transport-areas.md) adds `--merge-areas` to the transfer diagnostics. Use it with `--transfer-sample` for the LA opening, or with `--preview --district --transfer-compare --fingerprint` for a live preview and a detailed replay with three timing comparisons.

[GP-176 on directional transfers](../../../docs/simulation/transport-optimization/03-directional-transfers.md) pairs detailed and matrix detour searches at live prices with `--transfer-audit` or at zero delay before market feedback with `--transfer-sample`. Use `--preview --transfer-work` separately to test the expanded routes in the live market. Each flag sets the ten-minute guard.

[GP-175 on sparse work tables](../../../docs/simulation/transport-optimization/02-sparse-accessibility.md) uses `--sparse-work` for packed work state. Use `--observe-work` with and without that flag for three matched route observations before the opening market. Both options enable the ten-minute guard.

[GP-173 on bounded work detours and speed assumptions](../../../docs/simulation/transport-optimization/01-bounded-commuting.md) compares matched searches on the detailed graph. Use `--detour-sample` for the diagnostic, or add `--bounded-detours` to a live district run for the prototype. Both set the ten-minute guard. The game keeps the original routing policy.

[GP-171 on live district bids and compute time](live-districts.md) ranks the opening and completed stages of the first feedback update. The new `--first-update` diagnostic requests cancellation at ten minutes even without `--ten-minutes`.

[GP-170 on workplace district bids](district-bids.md) pools compatible wage bids in the live completion auction.

[GP-169 on hierarchical employment weights](hierarchical-work.md) tests the 1,500-district prototype against the live opening market.

[GP-168](labour-grid.md) screens a separate employment geography on the live opening market. The opt-in export stops before feedback and never commits.

[GP-167](selective-refills.md) measures selective road-capacity refills. Use `--audit-refills` with `--district --fingerprint` to compare full and selective calculations on identical live requests.

[GP-166](live-contracts.md) measures the live target of 64 employment offers with a second auction for remaining viable workers. [GP-165](contracts.md) records the historical controls.

See the [grouped bids and road refills benchmark](compact-refills.md), [sparse employment benchmark](sparse-employment.md), [shared commuting route benchmark](shared-routes.md), [turn pipeline and profiler](pipeline.md), [adaptive grid benchmark](adaptive.md), [wage bids and road capacity study](bids.md), [routing and work network study](routing.md), [shopping allocation study](shopping.md), [employment allocation study](employment.md), [computational cost study](complexity.md), [memory study](storage.md) and [original measurements](results.md). No result here advances the saved city.

Use `python tools/la-preview/benchmark/run.py --candidate-kernel` to compare ordered employment searches on synthetic inputs. This excludes bidding, roads and feedback.

## Reproduce

From the repository root with Python and the .NET 8 SDK, use these commands separately.

```powershell
python tools/la-preview/benchmark/run.py --ten-minutes
python tools/la-preview/benchmark/run.py --ten-minutes --regular
python tools/la-preview/benchmark/run.py --district --preview
python tools/la-preview/benchmark/run.py --district --regular --preview
python tools/la-preview/benchmark/run.py --suburban --preview
python tools/la-preview/benchmark/run.py --suburban --regular --preview
python tools/la-preview/benchmark/run.py --ten-minutes --audit-opening
python tools/la-preview/benchmark/run.py --routes-only
python tools/la-preview/benchmark/run.py --district
python tools/la-preview/benchmark/run.py --shopping-kernel
```

The standalone `--shopping-kernel` option compares the buffered and streamed versions of the same shopping rule on synthetic, mapped travel tables. It checks every margin and the exact priced trip lists. It skips city loading, road admission and forecasting. See [ShoppingBenchmark.cs](ShoppingBenchmark.cs).

For city runs the default input is `data/city.json`. To select the named LA save, append `data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json` to either command. Use the same library and city hashes as the report to reproduce the opening. The district option assumes the LA grid.

[run.py](run.py) builds a Release console executable against the working tree's model and IO code. It compiles the model directly. The shared simulation profiler supplies measurements. Console progress and audit hooks live in [Program.cs](Program.cs). Re-run the Python entry point after source changes. The executable copies the city and the current roads, templates and zones to a new scratch folder per run. It loads only that copy and commits to memory only. There is no Godot launch, UI, turn archive, persistent save or simulation setting override.

The default timer starts just before `new TurnSnapshot`, includes the live quadtree `CalculateTurn()` and ends after the in-memory commit. The benchmark checks the live default of fractional hiring with spillback and adaptive routes. Developing turns include shopping feedback. The district option keeps blocks in the half-open rectangle [92,108) × [118,134) in block coordinates and road sections with both endpoints within its closed boundary. It prunes invalid junctions, exits and perimeter overrides before timing. This removes outside trips and opportunities and changes the congestion pattern.

Use `--grid-only` to check the live partition without solving any markets. Use `--preview` to stop after the developing forecast and skip the in-memory commit. The old `--adaptive` flag remains an alias for preview. Use `--regular` only for an explicit placement-resolution comparison with the same live economic method. See [quadtree turns](quadtree-turns.md). Use `--suburban` instead of `--district` to compare a less dense crop at [168,180) × [192,204). Both crops are isolated and exclude outside opportunities.

Use `--no-profile` for the same calculation with stage timing disabled. Add `--fingerprint` to a small district run to compare economic results and directed costs. It serializes the selected results after the timer stops and can require substantial memory. The process allocation and peak figures include this diagnostic when enabled.

## How to read the output

- A completed run returns 0. Check the settlement flag separately. Rounds count feedback updates. Pricing also runs on the initial assignment.
- The full command without flags has no time limit. The player's performance target is under 600 seconds for a complete LA turn. The optional `--ten-minutes` flag requests cooperative cancellation after 600 seconds. This benchmark excludes UI and archive time, so fitting the calculation in the budget would still require an end-to-end check.
- On this cold LA opening, add `--audit-opening` to enumerate the highest qualification tier independently before and after parking. It compares each candidate and its weight against scalar reads when generated, hashes the directed free-flow table across network setup, checks parking increments for every pair, and compares the opening counts. These extra checks consume time inside the ten-minute limit. The row checks are included in proposal generation and the table hashes in their surrounding intervals. It assumes a populated top tier and the default travel decay.
- For road capacity look at `corridor proposed loads`, `corridor limits`, `corridor accepted loads` and `corridor grants`. Each refill separates requests, limits, grants and reload, and commit. Use self times because commit is nested inside the grants stage.
- Route progress reports completed destinations and packed policy bytes. The table separates search, sorting, route choices, access and travel times, packing and direct trees. Packed bytes exclude direct trees and travel tables.
- Exit 2 is the requested `--routes-only` stop after all destinations, departure checks and parking. It measures the opening and produces no forecast.
- Exit 3 means the time limit expired or the benchmark detected less than 512 MiB available commit on Windows. The game has neither benchmark limit. The profile includes the time spent in the interrupted stage. Process startup, compilation, copying and loading happen before the timer.
- Large maps use the system temporary directory for file-backed data. Allow ample disk space. The full solve can need tens of GiB. Route storage bytes, managed heap use, cumulative allocations and process working set measure different things.
- The table reports stage calls, elapsed seconds and allocated MB on the calculation thread. **Self** excludes child stages. **Total** includes them. Sort by self time to find the biggest costs. Only add the self columns. Counts cover one calculation including all updates. A cancelled run includes the partial interval and is marked incomplete.
- Console progress timestamps are cumulative. Historical studies used different interval boundaries. Match endpoints and inputs before comparing. Runtime warmup, garbage collection, optional audits and logging affect the measurements. Cumulative allocations include memory already collected. Peak working set includes loading.
- These are planning estimates. No physical vehicles are loaded and empirical accuracy is unmeasured.
