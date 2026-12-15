# GP-165 · Fewer fractional employment contracts

**Historical decision.** This study initially retained full offers in gameplay. The subsequent user decision adopted target 64 with a second auction in [GP-166](live-contracts.md). The measurements and thresholds below describe the original experiment.

## Experiment

The hypothesis was that sampling small offers before wage sorting would reduce paid contracts by at least 50% and turn time by 20% without materially changing local hiring. The [registry](../../../docs/traffic/validation/scenarios.json) records the review thresholds. At the time only the test and benchmark projects compiled the sampler.

All arms use the developing fractional spillback turn with adaptive routes, live shopping feedback, 600 s bins, the combined 5,400 s hiring limit and independent repricing. The trial changes which offers enter the wage auction. It leaves access screening, departures, priority bookings, retained contracts, nested wage limits, exchanges, both road directions and final payroll checks intact.

For each large home and skill row, divide the sum of open gravity weights by the target. Keep weights above this threshold intact. Keep each smaller weight with probability equal to its ratio to the threshold, raising selected weights to the threshold. Use a fixed hash of home and slot, in slot order. Preserve this scaling on repeat bids within the auction. Keep the original row if all draws miss. The target controls expected offer count, with no hard cap on employment relationships. Slot indices can change between tiers. Expected weight preservation does not guarantee unchanged hires after competition.

The full vacancy check still identifies workers with a remaining direct opportunity as unresolved. After seeing the first trial's increase, we added an optional second auction. Reopen all eligible slots for those workers before exchanges, using the remaining openings and the same wage bookings. This auction uses the ordinary iteration limit and cannot launch another auction. Road checks still apply to the merged result.

## Dense Los Angeles district

One cold run per arm, 253 placements and 298 quadtree areas in the [GP-164 district](compact-refills.md). All three remained unsettled after 30 updates. Paid contracts count positive home/skill/slot records after pay acceptance, including provisional and constrained payrolls across all updates. Site pairs count distinct positive home/workplace relationships at the close. Neither count measures unique people.

| Measure | Full offers | Target 64 | Target 64 + second auction |
|---|---:|---:|---:|
| Work offers including repeats | 59,816,066 | 7,584,675 | 8,603,862 |
| Paid contracts | 46,390,260 | 10,861,720 | 14,493,386 |
| Road refill requests | 32,683,837 | 3,821,667 | 4,631,790 |
| Final site pairs | 87,612 | 55,015 | 75,471 |
| Assigned and below 90 min | 399,715.345 | 399,762.882 | 399,649.504 |
| Unmatched | 33,026.014 | 13,799.773 | 33,026.019 |
| Unresolved hiring | 21,084.364 | 40,263.068 | 21,150.200 |
| Vacancies | 63,311.316 | 63,263.778 | 63,377.157 |
| Mean outward / return (s) | 637.74 / 703.35 | 626.35 / 707.54 | 628.38 / 704.94 |
| Unmet shopping | 113,505.67 | 113,933.55 | 113,905.10 |
| Largest absolute change in resident hires across 20 cells | — | 0.94% | 1.23% |
| Largest absolute change in jobs filled | — | 2.34% | 1.82% |
| Retention / reservation pay (s) | 14.77 / 9.71 | 4.96 / 3.29 | 6.40 / 3.96 |
| Work proposals (s) | 8.24 | 7.56 | 8.36 |
| Cumulative managed MB / peak working set MB | 7,811 / 636 | 3,998 / 654 | 4,815 / 671 |
| Whole turn (s) | 85.57 | 62.94 | 64.56 |

Cells group simulation area coordinates in 1,024 m squares. The comparison uses a denominator of at least 100 workers. Every cell passed the 3% checks. Repriced queued and outstanding demand were below 5e-9, with zero held, deferred and residual road offers. These are statistical estimates. Physical stranded stock and empirical validation are unmeasured.

The second auction recovered most of the increase in unresolved hiring, but 65.84 extra workers remained unresolved, above the 0.01 review threshold. It reduced paid contracts by 68.76% and final pairs by only 13.86%. Retained assignments can accumulate across price updates. Forming proposals still scans the eligible set before sampling, which limits the benefit on large maps. The 24.55% lower elapsed time is a single comparison on a variable machine. No claim about full LA runtime.

## Bridge decision

Use the 200-placement DecisionStudy district. Compare the same highway with and without its eastern exit. Use a target of 12 here to exercise sampling on smaller rows. This stress test does not measure the effect of target 64 on the bridge.

| Measure | Full offers | Target 12 | Target 12 + second auction |
|---|---:|---:|---:|
| Extra western residents hired with bridge | 10,031.52 | 10,008.26 | 10,032.09 |
| Citywide jobs below 90 min with bridge | 359,500.20 | 356,863.49 | 359,063.18 |
| Citywide jobs below 90 min without bridge | 348,814.49 | 348,505.46 | 348,730.81 |
| Unmet shopping visits without bridge | 20,731.96 | 16,702.33 | 15,785.25 |
| Unresolved workers with / without | <0.001 / <0.001 | 64.21 / 318.94 | <0.001 / <0.001 |
| Updates with / without | 9 / 9 | 30 / 30 | 16 / 23 |

Both samples preserved the direction and approximate size of the western employment gain. Only the full and second-auction arms settled in both layouts. Unmet shopping with the bridge was below 1e-9 in all three. Without it, the second auction estimated 4,947 fewer unmet visits than full offers, a 23.86% difference. This changes the apparent shopping benefit of the exit. The runs stopped at different updates. A follow-up should compare staffing, admitted visits and road denials at matched updates before attributing the difference to a particular mechanism.

## Measurement record

Working tree based on `a40efef`, .NET 8.0.34 x64 Release. One synchronous calculation per input and arm, 144 daily bins. LA time includes snapshot through in-memory commit and profiling, excluding build, loading, fingerprint output, UI and disk history. Cumulative managed allocations include temporary work. Process peak includes input load. Bridge runs used evolving snapshots without timing comparisons. No player saves changed. Local logs are under `tools/la-preview/out/contracts` in `base.log`, `64.log`, `complete.log` and `finaltests.log`.

| SHA-256 | Value |
|---|---|
| LA city | 76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664 |
| Library | 35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3 |
| District | C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3 |
| Connected | 3DF52805B939828E8E220EDC161FC96AE94A6453C19D85F50333D97A8FF4ABA1 |
| Divided | 97671D78B418C4E016918B4EE8362972201EE09FA7271258E60D7810E5BC4FF4 |
| Model and Io, baseline | b6642732ccb436087d68efcf50f7ed0e84653d037f1f678f91207e82b45e470f |
| Model and Io, first trial | dba3e89e6461333c59f026187b40abd43d801fb927b8ba9ff34ff390f2519b41 |
| Model and Io, second trial | eb2d5d11562a135e0fb7b488350b0187bc612001ed9d6497c48792de9362ed74 |
| ContractStudy.cs, second trial | B2D9EAF317EC7E8FBE032D71709C094F8CF9B3CDFF20CAA9419706BA636163CB |
| LA district, full offers | 09F3C6247D24AD0BFC2EDD9DACA647724F27193B685F5B58DCA449B7C25D6C68 |
| LA district, sampled | 934D727C6F17A1E7272AAD2801EFF770E3136E626E47CEC17EE2374C0B50FA30 |
| LA district, second auction | 5318F4F2A634C41B004F1F990BC48550E28DEA7F61C051734C0B64E3B050F713 |

## Reproduce

These are historical policy controls. Use the current default for live forecasts. Discuss older controls before running them. The current benchmark requires an explicit zero target to reproduce full offers.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
python tools/la-preview/benchmark/run.py --district --fingerprint --contracts=0 $city > base.log
python tools/la-preview/benchmark/run.py --district --fingerprint --contracts=64 $city > sampled.log
python tools/la-preview/benchmark/run.py --district --fingerprint --contracts=64 --complete-contracts $city > complete.log
python tools/la-preview/benchmark/compare_contracts.py base.log sampled.log
python tools/la-preview/benchmark/compare_contracts.py base.log complete.log
$env:MEGABLOCK_BENCH = "1"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~ContractStudyTests" --logger "console;verbosity=detailed"
```
