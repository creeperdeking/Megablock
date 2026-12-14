# Los Angeles 2019 turn benchmark

The [measurements](results.md) cover the full opening up to its memory limit and complete, independent runs on a district. No result here advances the saved city.

## Reproduce

From the repository root with Python and the .NET 8 SDK, use these commands separately.

```powershell
python tools/la-preview/benchmark/run.py
python tools/la-preview/benchmark/run.py --district
```

By default the input is `data/city.json`. To select the named LA save, append `data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json` to either command. Use the same library and city hashes as the report to reproduce the opening. The district option assumes the LA grid.

[run.py](run.py) builds a Release console executable against the working tree's model and IO code. It inserts extra timing points into disposable source copies in `tools/la-preview/out/benchmark`. A changed insertion point fails the build script. Re-run the Python entry point after source changes. The executable copies the city and the current roads, templates and zones to a new scratch folder per run. It loads only that copy and commits to memory only. There is no Godot launch, UI, turn archive, persistent save or simulation setting override.

The timer starts just before `new TurnSnapshot`, includes `Calculate(evolve:true)` and ends after the in-memory commit. The benchmark checks the live default of fractional hiring with spillback and adaptive routes. Developing turns include shopping feedback. The district option keeps blocks in the half-open rectangle [92,108) × [118,134) in block coordinates and road sections with both endpoints within its closed boundary. It prunes invalid junctions, exits and perimeter overrides before timing. This removes outside trips and opportunities and changes the congestion pattern.

## How to read the output

- A completed run returns 0. Check the settlement flag separately. Rounds count feedback updates. Pricing also runs on the initial assignment.
- Exit 2 means the turn stopped before allocating the travel matrices. The guard compares their payload plus all route offset arrays with Windows available commit and remaining managed heap budget. This is a minimum check. Other arrays can require substantially more memory. On systems with more available memory, the full command may continue into an expensive solve.
- When that guard trips, a separate diagnostic compiles policies for 256 evenly spaced destination indices on the full graph. Each search evaluates every origin. It discards policies after counting their array bytes and skips the matrix writes. It cannot pass partial routes to the turn. No hiring, feedback rounds or development run for that city.
- Each checkpoint records the time **since the previous checkpoint**. Repeated intervals with the same name are summed. The nested proposal and acceptance totals overlap these intervals. Do not add them again. Timing includes runtime warmup, garbage collection and logging. Cumulative managed allocations count repeated allocations even after collection. Peak working set includes loading.
- These are planning estimates. No physical vehicles are loaded and empirical accuracy is unmeasured.
