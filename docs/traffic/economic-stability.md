# Phase 8E · Economic stability and adaptive stopping

Select **Fractional + spillback + adaptive routes** in City simulation. In **Travel & housing**, the economic stability panel shows the last five hiring rounds, how far each outcome moved and how much of the city passed the local checks. The independent travel check appears separately. Preview and Next turn use the same test. Development happens once after the final check. Other methods and fixed-stock comparison runs keep their previous rules.

## What counts as stable

Hold stocks, demographics and the last committed rent history fixed inside the solve. For each of the last five assignments, price the work and shopping demand that assignment generated. Use the actual route shares proposed in that round before updating routes. These are statistical estimates with 600 s bins. The final review still prices assigned commutes independently.

The range is the maximum minus the minimum over **all five rounds**, so a temporary spike still counts if the two endpoints agree. For relative changes divide the range by the minimum. A constant zero has zero change. A change from zero has no finite relative range. Unavailable measures cannot certify stability.

| Outcome | Check |
| --- | --- |
| Filled positions | Relative range below 1% |
| Mean daily commute | Range below 120 s |
| 90th percentile commute | Range below 180 s |
| Share of hires strictly below 90 minutes | Range below 2 percentage points |
| Total congestion delay | Relative range below 5% in estimated vehicle-hours across work and shopping |
| Local employment rate | At least 95% of workers live in blocks with a range below 3 percentage points |
| Local residential land value | At least 95% of occupied dwellings are in blocks with a relative range below 5% |

Local employment uses the fraction of the block's workforce assigned to jobs. Housing uses the [occupied residential rent per gross square metre](home-choice.md) before moves or construction, with each round's earnings, essential expenses, comparable access and asking prices. Empty homes have no weight. A known occupied dwelling with missing prices cannot count toward stable coverage. Unknown occupancy at a populated site prevents certifying the housing share. A city without measured commutes or occupied housing has incomplete coverage.

## How a turn ends

- After at least five observations, all seven outcome checks must pass. Changes to particular assignments and route shares remain visible and do not veto an otherwise stable result. The 40–75 minute review band and 90% commute coverage objective do not steer stopping.
- The independent travel check and capacity safeguards still apply. In particular, average absolute leg errors summed per worker must be at most 30 s, and independently repriced assignments over the inclusive 5,400 s daily budget must total at most 0.01 workers. Unresolved workers, pending demand and metering residuals each have a 0.01 tolerance. Keep the existing service and reservation bounds. A stable economy can therefore still have an uncertain travel estimate.
- Stop at the first qualifying round or finish all 30 and show the outstanding problems. A change to a block or travel policy starts a fresh window. Prior travel estimates can still warm-start the calculation.
- Save the aggregate measurements with each hiring round. Keep per-block observations only for the current five rounds. Reuse rent bid storage and clear all offers between observations. Quotes have no effect on hiring, construction, moves, income history or travel within the solve. Existing reports without these observations retain their original diagnosis.

## Verification

GP-090 exercises a stable mixed block, a shock inside a rolling window, unequal local weights, missing estimates, assignment and route turnover, a failed independent review, a single development step and saved reports. GP-091 uses the [benchmark instructions](validation/README.md) with an isolated copy of Uniform zoning. See [GP-089](spillback.md) for the earlier 30-round measurements.

### Uniform zoning results

Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Opening city SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The control used the earlier Phase 8D solver with the same current intersection layout and template geometry as Phase 8E. This matters because those sources changed since the previous GP-089 experiment. Each sequence used a separate copy of the input and kept all eight commits in memory.

All eight developing turns ran 30 rounds. None of the 208 five-round windows qualified. The table shows the last window in each turn. The two coverage columns give the percentage of workers and occupied dwellings in blocks passing the corresponding local test.

| Year | Jobs range | Mean range (min) | P90 range (min) | Below 90 range (points) | Worker coverage | Home coverage | Delay range |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 1.40% | 3.25 | 5.48 | 5.05 | 86.00% | 96.80% | 14.64% |
| 2010 | 1.32% | 4.91 | 11.67 | 7.58 | 82.67% | 97.96% | 27.52% |
| 2012 | 2.02% | 5.84 | 10.85 | 5.84 | 89.68% | 96.13% | 27.57% |
| 2014 | 1.00% | 2.88 | 4.05 | 4.38 | 83.28% | 98.09% | 14.79% |
| 2016 | 1.77% | 3.59 | 6.50 | 3.72 | 87.53% | 97.10% | 14.92% |
| 2018 | 0.38% | 1.14 | 2.38 | 2.84 | 89.06% | 98.84% | 5.20% |
| 2020 | 2.50% | 6.37 | 15.62 | 7.87 | 85.04% | 95.27% | 36.41% |
| 2022 | 0.82% | 1.81 | 5.00 | 3.42 | 86.57% | 96.93% | 9.42% |

The citywide commute objectives were met every turn. Across all turns, the hire-weighted mean was 45.07 minutes and 96.80% of hires were strictly below 90 minutes. Those outcomes can coexist with uncertainty. In 2018, for example, the mean and P90 ranges passed but the share below 90 minutes moved 2.84 points. In the best window anywhere in the sequence, 91.63% of workers lived in blocks with employment varying by less than three points. The target was 95%. Delay failed in 204 windows and the share-below-90 range failed in 198. Worker reassignment was never a stopping criterion.

For each final review, held and deferred demand were zero. There were fewer than 0.000002 pending vehicle equivalents and fewer than 0.000001 unmet shopping visits. No actual vehicles, stranded travellers or activity credits were simulated. GP-027 empirical validation remains **NOT_MEASURED**.

The matched Release control, first monitored sequence and final optimized sequence agreed on all shared simulation fields, including all 240 rounds. Comparisons exclude timings, memory counters and newly added measurements. Each test passed the input hash check. The final run also checked the monitored mean, P90, under-90 share, employment and covered occupied rent against the final reports.

Timings include snapshot capture through in-memory commit, excluding loading the save, serialization, compilation and rendering. The control and final run overlapped on a shared machine, each using its own single-threaded solver. The control took 539.23 s in total. The optimized run took 541.60 s, with individual turns between 46.26 and 90.07 s. These observations meet the 180 s review threshold for this layout. No early stops occurred here and the timings do not establish a speedup. Eight-turn cumulative managed allocations on the test thread were 7.59 GB for the control, 12.59 GB in the initial monitor and 8.03 GB after reusing bid storage. Peak process working sets were 0.33, 0.34 and 0.35 GB respectively. The 2,000-block runtime remains unmeasured for this method.
