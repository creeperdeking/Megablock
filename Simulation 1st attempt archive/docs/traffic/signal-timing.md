# Red lights and boulevard coordination

All four City simulation methods estimate stops during Preview turn and Next turn. In **Access → Road pressure**, select a signal movement to see the additional work commute wait and the time coordination saves in each direction. These costs also affect shopping trips, route comparisons and the independent final commute check. The free-flow screen and 5,400 s daily budget are unchanged. Older travel expectations are invalidated once. Archived reports retain their original estimates.

## How it works

For a cycle of C seconds and green share g, a uniform arrival sees red with probability 1 − g. On average, half the red remains, giving an expected wait of C(1 − g)² / 2. A 60 s cycle with half green adds 7.5 s. The existing junction plan supplies the local cycle and green shares. An inactive junction adds no delay. An unallocated movement at an active junction uses the zero-green limit for estimating potential trips. The estimate grants no service.

The grid suggests alternating offsets one block of driving time apart. At 50 km/h a 768 m block takes 55.3 s, giving a target cycle of 110.6 s. The target follows the configured speed and stays within the 60–150 s cycle range. It provides a reference for estimating green overlap in both directions. Local cycle lengths, phase splits and capacity stay unchanged.

- Trace the straight approach back to the preceding signal across mid-block access points. Estimate the continuing share separately for work and shopping in each direction. First approaches and protected lefts receive no discount. A driver entering midway dilutes the average saving on the shared through/right phase.
- Reduce the saving for poor spacing, unequal green windows, drift between local cycles over ten minutes and traffic pressure on the corridor or either movement. Queued or saturated approaches interrupt the wave. Ordinary pricing groups unchanged periods and accounts for time needed to clear a prior queue.
- Add only the expected wait exceeding the queue delay already charged for that direction and trip purpose. Spillback pricing assigns waiting to the approach, so the movement gets only the excess. Running time stays separate. The inspector reports the saving left after this adjustment. Incremental red-delay exposure uses requested movement volumes.

This is an average cost estimate. It does not schedule lights, follow individual vehicles or guarantee a sequence of greens. Empirical validation remains NOT_MEASURED.

## GP-083 and GP-084

GP-083 exercises two crossings, local entries, left turns, opposing directions, timing mismatch and queue overlap. GP-084 freezes each local city's standard preview assignments, routes and served shopping. It prices the same requests three ways within each row. Signal service, metered flow and waiting stock stay unchanged. All eligible pair costs respect the free-flow lower bound and coordinated costs fall between the other two estimates.

Changes below are worker-weighted daily round-trip seconds. Independent and net increases are relative to omitting red waits. Savings are relative to independent lights. Crossings are the share of assigned workers newly above 90 minutes with coordination versus omitting stops. The last column gives median pricing milliseconds in the order omitted, independent, coordinated.

| Local city | Storage | Independent increase | Saving | Net increase | Crossings | Pricing ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Uniform zoning 2002 | Off | 263.4 | 26.4 | 237.0 | 0.95% | 431 / 586 / 552 |
| Uniform zoning 2002 | On | 225.6 | 17.6 | 208.0 | 1.12% | 1839 / 2613 / 1837 |
| Separated zones 1950 | Off | 293.6 | 52.2 | 241.4 | 0% | 60 / 68 / 67 |
| Separated zones 1950 | On | 293.6 | 52.2 | 241.4 | 0% | 141 / 149 / 182 |
| very separated 1950 | Off | 71.9 | 12.1 | 59.8 | 0.97% | 71 / 78 / 88 |
| very separated 1950 | On | 53.4 | 7.3 | 46.1 | 0.46% | 200 / 207 / 243 |

The 1% review threshold was exceeded on Uniform zoning with storage. The 10% pricing overhead threshold was exceeded in five rows. Use grouped periods for ordinary pricing and retain these findings for performance review. The experiment isolates travel costs. Changes to employment after rematching and end-to-end turn overhead remain unmeasured.

At midnight all runs had less than 0.01 outstanding and storage runs had zero held starts. Ordinary metering remained unsettled in Uniform zoning and very separated, with about 54,941 and 22,704 deferred gate requests, respectively. Storage restricted entry on 334 and 80 roads in those cities. Deferred gate requests can include several movements per journey. No physical completion or stranded-vehicle count is inferred.

## Reproduction

Run from the repository root with the same local saves and templates.

```powershell
$env:MEGABLOCK_BENCH='1'
$env:MEGABLOCK_RESULTS='.godot/signal-periods'
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~SignalTimingTests
```

[Recorded results](validation/signal-timing-results.json) include the dirty revision, source, city and demand hashes, separate outward and return costs, timings, calling-thread allocations and queue diagnostics. The source hash covers sorted repository paths, a NUL separator and LF-normalized contents for each C# file in src/Model and src/Io plus tests/SignalTimingTests.cs. Lost and recovered opportunities count jobs separately for each home catchment.

Release .NET 8, single-threaded, 144 × 600 s. One warm-up and three rotating timed repetitions per policy. Pricing includes signal preparation and resource costs. It excludes pair evaluation, UI, file access and setup. Preparation time separately includes a standard preview, route compilation and demand aggregation. Coordinated pricing allocated 4.4–12.6 MB per pass. Shared machine load and the short sample limit timing precision.
