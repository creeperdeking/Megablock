# 1C · Starting work travel below free-flow speed

**GP-174 · 15 December 2026 · Model 1.9.0 · Full candidate coverage**

**Keep the current opening.** A 50% starting speed took 78 feedback updates across six cases, compared with 70 at free flow. The sum of median preview times rose **15.9%**, from 2.186 to 2.533 seconds. Starting at 80% was essentially tied with free flow. No treatment met the adoption targets. The next optimization to test is [sparse storage and processing of the exact candidate set](README.md#progress-tracker).

The [LA speed screen](01-bounded-commuting.md) measured how much work a smaller initial search might avoid. This experiment asks a different question. If the solver keeps access to every candidate, does starting with slower roads improve convergence? The forecasts used the live developing **Fractional + spillback + adaptive routes** method with shopping feedback. All changes to starting prices were confined to the test assembly.

## What happened

| Initial road speed | Updates | Settled | Preview time | Allocated MB | Largest hiring change | Largest served visit change | Largest mean commute change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100% | 70 | 5/6 | 2.186 s | 411 | — | — | — |
| 80% | 70 | 5/6 | 2.182 s | 419 | 0.19% | 0.05% | 36.6 s |
| 60% | 76 | 5/6 | 2.536 s | 452 | 0.30% | 0.21% | 34.0 s |
| 50% | 78 | 5/6 | 2.533 s | 458 | 0.35% | 0.34% | 32.1 s |
| 40% | 77 | 5/6 | 2.559 s | 458 | 0.36% | 0.55% | 36.5 s |
| 50% after setting offers | 78 | 5/6 | 2.707 s | 461 | 0.11% | 0.02% | 31.2 s |

Updates sum one forecast per case. Time and cumulative managed allocation sum the six case medians. Changes are maximum absolute differences from the corresponding 100% case. The [36-case results](01c-work-start.csv) include all six timings per row, hashes, employment, directional costs, budget checks, shopping, queues and paired interventions.

The [registered hypothesis](../../traffic/validation/scenarios.json) required at least 10% lower time and fewer updates. Other review targets were no lost settlements or reversed intervention effects, employment and served visits within 1% of control, and mean daily commute within 60 seconds. The 50% start met these outcome ranges but failed both performance tests.

### The long corridor accounts for the slowdown

| Layout | Sites | Updates at 100% | Updates at 50% | Time at 100% | Time at 50% |
| --- | ---: | ---: | ---: | ---: | ---: |
| Mixed local neighbourhood | 6 | 7 | 6 | 0.302 s | 0.296 s |
| Two banks without the far highway exit | 32 | 8 | 8 | 0.573 s | 0.474 s |
| Same banks with the exit | 32 | 6 | 6 | 0.423 s | 0.480 s |
| Busy corridor, one lane each way | 12 | 30 | 30 | 0.295 s | 0.345 s |
| Same corridor, three lanes each way | 12 | 10 | 10 | 0.116 s | 0.116 s |
| 64-block corridor | 28 | 9 | 18 | 0.478 s | 0.823 s |

On the 64-block corridor, 100 active home–workplace pairs were initially within budget at free flow including parking. At half speed only 66 qualified. Both forecasts ended with 99 eligible pairs. The 50% forecast restored 24 in its first four updates and the last of the 33 by update 12. Those restored pairs accounted for 1,073.2 final hires. The five-assignment economic stability check first passed at update 18.

This explains why the opening alone can mislead. The first independently priced assignment after an update averaged 1,207 seconds at the 50% start. As distant workplaces became eligible, that mean rose to 1,714 seconds. The ordinary opening ended at 1,746 seconds. Its 7,739.1 hires left 260.9 workers unmatched, compared with 7,711.9 hires and 288.1 unmatched at half speed.

### Opening offers carry part of the effect

The ordinary cold opening uses work access to help determine neutral staffing, wages and shop offers. Those offers then stay fixed within the solve. The extra control let the ordinary opening set them before applying 50% work prices to bidding. Office pay, variety and basket price matched the 100% opening exactly in every case.

On the long corridor, applying the speed change later reduced the hiring gap from 27.3 to 0.9 workers. It still took 18 updates. The initial economic offers explain much of the employment difference here. They do not explain the extra rounds.

### Player decisions

* **Open the far highway exit.** No workers crossed west to east without it. About 10,446 crossed with it under every start. Citywide employment below 90 minutes rose by 9,400 at 100% and 9,387 at 50%. At 50%, served shopping rose from 11,503 to 12,090 visits citywide, while unmet visits on the west bank rose from 12,800 to 13,157. Aggregate delay rose from 244 to 1,348 hours as access expanded.
* **Widen the busy corridor.** All starts reduced mean commute and aggregate delay. With the 50% start, mean daily travel fell from 1,083 to 1,052 seconds and estimated delay from 98.0 to 31.7 hours. The employment gain was small and sensitive to initialization. Widening added 14.8 hires at 100%, 3.5 at 50%, and lost 0.6 at 40% and 2.1 in the late 50% control. The last two failed the direction test. The one-lane case **never settled** within 30 updates. Its small hiring differences cannot establish a dependable employment benefit.

Every filled job reviewed strictly below 90 minutes in these cases. No final assignment exceeded the inclusive 5,400-second budget. Maximum worker-weighted absolute leg error summed across directions was 49.0 seconds. Final pending queues were below 1.5 × 10⁻¹¹, held demand, deferred demand, metering residuals and shopping road denials were zero. There were no departures. Unresolved labour was below 0.0014 workers. Unmatched workers and unserved shopping remained substantial in several cases. The CSV separates them. These are planning estimates. No physical journeys were loaded. Empirical accuracy remains NOT_MEASURED.

## Implementation and audit

The [experiment](../../../tests/WorkStartStudy.cs) uses two optional calls in [EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs). They compile out of the game. With no compatible saved prices, initial extra work delay on each directed link equals its free running seconds multiplied by `100 / speedPercent − 1`. Both peaks start with the same factor. Turn penalties start at zero. Fixed parcel access, internal trips and parking stay unchanged. Subsequent work and shopping delays follow their ordinary separate updates. No speed assumption is reapplied. At 100% the original cold path runs unchanged. Compatible saved expectations always win.

Free-flow departure proofs, parking assignment, shared road capacities, wage competition, all candidate paths, full detours, stopping rules and the independent review stayed active. The 50% condition changes prices before opening offers. The late control calculates an additional opening price table after the offers are fixed. Its runtime includes that extra work. No sparse search or frontier deferral was enabled.

The six synthetic inputs use the live adaptive grid. The local case has 24 mixed blocks. Two 4×4 banks share a highway whose far exit is toggled. The 12-block corridor has homes to the west and offices to the east. Both horizontal perimeter roads change from one to three lanes in each direction. The 64-block line has residents and offices at 16-block intervals, offset by three blocks, with shops throughout. Input hashes include perimeter overrides.

Two separate Release test processes each ran three measured repeats of 36 combinations, **216 previews** in total. The second batch checked sensitivity to noisy short timings. The first batch's totals for 100% and 50% were 1.919 s and 2.423 s. The second gave 2.452 s and 2.655 s. Both batches reproduced all recorded non-timing outcomes exactly. The 80% timing advantage changed sign between batches. There is no reliable speed gain at 80%.

One untimed local preview preceded each batch. Start order rotated across cases and repeats. Each single-threaded timer began immediately before a fresh `TurnSnapshot` and ended when `CalculateTurn()` returned, including preparation, feedback, review, census and development. Measurements exclude fixture creation, compilation, result checks, serialization, Godot, commit and save publication. Allocation counts are cumulative bytes on the calculation thread. One planning day used 144 ten-minute bins. No LA run was required. Six small layouts cannot predict metropolitan convergence or the benefit of a future sparse implementation.

The first batch completed successfully. A separate test then exposed a measurement mistake. Reading shopping prices from the retained opening after feedback returned the market's updated prices. The corrected test captures them at the opening itself. It verifies identical opening shopping times, unchanged free-flow bounds and saved warm starts. All 69 selected live and analytical checks passed, and the second benchmark reproduced the first batch.

Working tree based on `a40efef` with pre-existing edits, .NET 8.0.34 x64. SHA-256 for the sorted model and IO sources was `e9d8bc2e68cb2080b85abaa2661bcab033db627bce9008fb145c53ff9386925a`. The final test source was `c08412a3d7bef562909ee841dd7a84947db40171103379d8eda65f8bfed15d61`. Raw JSON including round histories is local to the results directories below.

## Reproduce from the repository root

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~WorkStartStudy.ColdAndWarm|FullyQualifiedName~WorkStartStudy.Recovery|FullyQualifiedName~TrafficRegistryTests"
$env:MEGABLOCK_BENCH = "1"
foreach ($batch in "gp174", "gp174-repeat") {
    $env:MEGABLOCK_RESULTS = "tools/la-preview/out/$batch"
    dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~WorkStartStudy.Compare"
}
python tools/traffic/work_start.py tools/la-preview/out/gp174/work-start tools/la-preview/out/gp174-repeat/work-start --csv tools/la-preview/out/work-start.csv
```
