# Los Angeles 2019 turn benchmark

See the [adaptive grid benchmark](adaptive.md), [wage bids and road capacity study](bids.md), [routing and work network study](routing.md), [shopping allocation study](shopping.md), [employment allocation study](employment.md), [computational cost study](complexity.md), [memory study](storage.md) and [original measurements](results.md). No result here advances the saved city.

## Reproduce

From the repository root with Python and the .NET 8 SDK, use these commands separately.

```powershell
python tools/la-preview/benchmark/run.py --ten-minutes
python tools/la-preview/benchmark/run.py --ten-minutes --adaptive
python tools/la-preview/benchmark/run.py --district --preview
python tools/la-preview/benchmark/run.py --district --adaptive
python tools/la-preview/benchmark/run.py --suburban --preview
python tools/la-preview/benchmark/run.py --suburban --adaptive
python tools/la-preview/benchmark/run.py --ten-minutes --audit-opening
python tools/la-preview/benchmark/run.py --routes-only
python tools/la-preview/benchmark/run.py --district
python tools/la-preview/benchmark/run.py --shopping-kernel
```

The standalone `--shopping-kernel` option compares the buffered and streamed versions of the same shopping rule on synthetic, mapped travel tables. It checks every margin and the exact priced trip lists. It skips city loading, road admission and forecasting. See [ShoppingBenchmark.cs](ShoppingBenchmark.cs).

For city runs the default input is `data/city.json`. To select the named LA save, append `data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json` to either command. Use the same library and city hashes as the report to reproduce the opening. The district option assumes the LA grid.

[run.py](run.py) builds a Release console executable against the working tree's model and IO code. It inserts extra timing points into disposable source copies in `tools/la-preview/out/benchmark`. A changed insertion point fails the build script. Re-run the Python entry point after source changes. The executable copies the city and the current roads, templates and zones to a new scratch folder per run. It loads only that copy and commits to memory only. There is no Godot launch, UI, turn archive, persistent save or simulation setting override.

The default timer starts just before `new TurnSnapshot`, includes `Calculate(evolve:true)` and ends after the in-memory commit. The benchmark checks the live default of fractional hiring with spillback and adaptive routes. Developing turns include shopping feedback. The district option keeps blocks in the half-open rectangle [92,108) × [118,134) in block coordinates and road sections with both endpoints within its closed boundary. It prunes invalid junctions, exits and perimeter overrides before timing. This removes outside trips and opportunities and changes the congestion pattern.

Use `--preview` to stop after the developing forecast and skip the in-memory commit. The `--adaptive` option implies preview and runs the same method through `CalculateAdaptive`, including grid preparation. Use `--suburban` instead of `--district` to compare a less dense crop at [168,180) × [192,204). Both crops are isolated and exclude outside opportunities.

## How to read the output

- A completed run returns 0. Check the settlement flag separately. Rounds count feedback updates. Pricing also runs on the initial assignment.
- The full command without flags has no time limit. The player's performance target is under 600 seconds for a complete LA turn. The optional `--ten-minutes` flag requests cooperative cancellation after 600 seconds. This benchmark excludes UI and archive time, so fitting the calculation in the budget would still require an end-to-end check.
- On this cold LA opening, add `--audit-opening` to enumerate the highest qualification tier independently before and after parking. It compares each candidate and its weight against scalar reads when generated, hashes the directed free-flow table across network setup, checks parking increments for every pair, and compares the opening counts. These extra checks consume time inside the ten-minute limit. The row checks are included in proposal generation and the table hashes in their surrounding intervals. It assumes a populated top tier and the default travel decay.
- The corridor refill breakdown separates adding road bids and computing cuts, refreshing road availability, and reviewing rejected workers. For the former `refill bids and loads` interval add `refill requests`, `refill limits`, `refill grants and reload` and `refill bids and loads` (now only committing the accepted loads). For the earlier combined totals add `first road check`, `retry road check`, `corridor refill` and `second corridor refill`.
- On large developing turns, `graph and shortest paths` now includes building the direct work trees. Add `network setup` to this interval for comparison with older runs. The nested routing timings separate search, sorting, route choices, access and travel tables, policy writes and finishing direct trees. The last three counters cover packed policies only. The reported policy bytes exclude direct trees and travel tables.
- Exit 2 is the requested `--routes-only` stop after all destinations, departure checks and parking. It measures the opening and produces no forecast.
- Exit 3 means the time limit expired or the benchmark detected less than 512 MiB available commit on Windows. The game has neither benchmark limit. A partial interval is reported separately. Process startup, compilation, copying and loading happen before the timer.
- Large maps use the system temporary directory for file-backed data. Allow ample disk space. The full solve can need tens of GiB. Route storage bytes, managed heap use, cumulative allocations and process working set measure different things.
- On a city with no prior economy, `opening shopping costs` includes the initial parking-adjusted visit costs. `opening shop allocation` measures the neutral visit calculation. The remaining `market setup` time covers business access, offers and reservation wages. Previously all three intervals were grouped together. The repeated `shop allocation` interval measures priced visits before road admission.
- Each checkpoint records the time **since the previous checkpoint**. Repeated intervals with the same name are summed. The nested proposal, acceptance, exchange and row finalization totals overlap these intervals. Cumulative allocation checkpoints include all completed work up to that point. Do not add them again. Timing includes runtime warmup, garbage collection and logging. Cumulative managed allocations count repeated allocations even after collection. Peak working set includes loading.
- These are planning estimates. No physical vehicles are loaded and empirical accuracy is unmeasured.
