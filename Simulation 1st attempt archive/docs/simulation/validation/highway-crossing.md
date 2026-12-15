# Why did the crossing carry no commuters?

> The metropolitan results below used earlier methods. See the [current bridge comparison](decision-stability.md). Reproducing an older method requires prior agreement and the additional environment setting `MEGABLOCK_HISTORICAL=1`.

[Reference cities](reference-cities.md) · [GP-128 test](../../../tests/CrossingStudy.cs) · [Scenario contracts](../../traffic/validation/scenarios.json)

**Both interchanges work. The highway's entrance ramps dominate the estimated cost.** In this particular city, cross-bank shopping keeps the return ramp overloaded even when nobody commutes across it. The model also remembers a large initial forecast. The resulting zero is an unsettled hiring decision. It does not establish that a real highway would carry no commuters.

This records the original control with shopping prices held fixed. [The follow-up experiment](shopping-feedback.md) uses the same opening with feedback enabled.

## What connects the two banks?

The highway meets north–south boulevards at (24, 20.5) and (28, 20.5) in block coordinates. Both ramps have incoming and outgoing boulevard links. The 3,072 m mainline between them takes about 101 seconds at 110 km/h. Each direction has 5,400 vehicles/hour of mainline capacity. Each entire interchange uses just one 1,800 vehicles/hour entrance and one 1,800 vehicles/hour exit, with 18 seconds per ramp. [HighwayPlan.Append](../../../src/Model/HighwayPlan.cs) builds those links. There is no other road across the gap.

The shortest free-flow road round trip took 7.9 minutes. Before congestion feedback the model assigned 1,439,182 western residents to eastern jobs and 90,009 eastern residents to western jobs. These are proposed matches, not vehicles that made the trip. The west-to-east work peak alone requested approximately 269,000 cars/hour at the western entrance. That is about 149 times its capacity. All crossing matches disappeared after the first update.

## Where did the 702 minutes come from?

All west-to-east workers must enter on the west in the morning and on the east in the evening. Tracking the six mandatory links gives an additive breakdown of the **cheapest** west-to-east hiring estimate after five updates.

| Component | Daily minutes |
| --- | ---: |
| Western on-ramp delay on the way to work | 33.41 |
| Eastern on-ramp delay on the way home | 655.92 |
| Both mainline and off-ramp delays combined | 0.05 |
| Everything else including running time, grid, circulation and parking | 12.54 |
| **Total** | **701.92** |

The two entrance delays account for 98.2% of this estimate. The local grid may also be busy. Its delay is unnecessary to explain the rejection because the eastern entrance alone exceeds the 90-minute budget. The mainline looks clear because the entrances meter traffic first.

## Why did the queue persist?

The west has five million opening residents, one million retail positions and no offices. The east has the same number of residents and retail positions plus all three million office positions. When commuting collapses, the west can fully staff its shops. The east staffs about 598,000 retail positions, enough for about 1.20 million daily visits against local demand near 1.50 million.

The final assignment sends 352,079 shopping visits west and 52,269 east. Each round trip uses each direction once. At 70% by car and 1.5 shoppers per vehicle, that implies **188,696 requested vehicle journeys per direction per day**. Even continuous service for 24 hours would provide only 43,200 slots at each entrance. These figures describe requested demand and a theoretical service ceiling. They are not observed traffic.

[EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs) freezes shopping times at the opening of the turn, using an earlier review when available. This fresh city starts with uncongested shopping times plus access costs. [Market.Shop](../../../src/Model/Market.cs) updates retail capacity as staffing changes, then allocates visits using those frozen times. Stores can therefore receive estimated sales for cross-bank visits even when the network could never accommodate that many cars. The turn reports almost no unserved shopping and substantial outstanding queues at the same time.

## Controlled replay

On the same opening, change only the shopping car share from 70% to zero. This removes shopping vehicles and changes parking pressure. Demand stays at 2,991,146 visits. This is a diagnostic control, not a proposed transport policy.

| Adaptive routes, one developing turn | Default | No shopping cars |
| --- | ---: | ---: |
| Western workers assigned east initially | 1,439,182 | 1,439,060 |
| Western workers assigned east after each of updates 1–4 | 0 | 0 |
| Western workers assigned east after update 5 | 0 | 7,548 |
| Eligible west-to-east block pairs at hiring | 0 | 2 |
| Cheapest west-to-east round trip at hiring | 701.9 min | 83.3 min |
| Estimated delay on the six mandatory links at hiring | 689.4 min | 71.1 min |
| Delay on the same links in the independent final review | 893.9 min | <0.1 min |

Adaptive routes uses 25% of each new delay estimate and retains 75% of the previous expectation. In the control, the first forecast produced 899.3 minutes of crossing delay. The next four pricing passes found **zero** on these links. Yet the cost used for the fifth hire still contains 899.3 × 0.25 × 0.75⁴ = 71.1 minutes. The independent final review prices the resulting assignments but does not reassign workers. In the baseline, the first forecast still contributes 107.2 minutes. The next four passes contribute another 582.2 minutes despite there being no commuters left on the crossing.

**Interpretation.** One pair of single-lane ramps serving two halves of a city of ten million is a credible bottleneck. A precise 702-minute commute or zero commuters is a poor prediction. The result combines physical design assumptions, continued shopping assignments against stale costs and the memory of an extreme first forecast. Repositioning the exits alone would leave the same ramp ceiling. A useful next test would update shopping costs within the turn, accounting explicitly for visits that cannot be served, and compare the same bridge with a second independent crossing.

## Evidence and reproduction

[CrossingStudy](../../../tests/CrossingStudy.cs) implements a test-only probe in [CongestionEstimate](../../../src/Model/CongestionEstimate.cs). The game compiler removes the partial method and its call. The test records the initial forecast, each hiring update and the final review. It checks both boulevard connections, positive initial cross-bank work, service limits, final totals and reconstruction of all six smoothed link delays. The GP-126 and GP-127 outcome checks remain open. GP-128 checks the diagnosis independently.

```powershell
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP ("crossing-" + [guid]::NewGuid())
$env:MEGABLOCK_BENCH = '1'
try {
    & 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~CrossingStudy.TraceBridge
    Get-ChildItem -LiteralPath $env:MEGABLOCK_RESULTS
} finally {
    Remove-Item Env:MEGABLOCK_BENCH
}
```

The two JSON files list gates in trip order, from western entrance to eastern exit, then eastern entrance to western exit. WestHires and WestVisits count crossings **originating** in the west. Per-link demand fields are daily vehicle requests, capacities are hourly, delays are in seconds. DesiredPeak records the requested hourly rate in the bin of peak metered pressure.

One sequential Release run per opening on the [GP-126 revision, model and age schedules](reference-cities.md#opening-fingerprints), with the diagnostic probe. Opening SHA-256 values were `F7ADFAF24F5620E6BF23D6D4249243BE343AD08B4AB7144541E14D6B2D112079` and `B4A7273D9D228CD11E7DBE48E6230A60F6B729EF1357B98B46203A1F742668C9`. The baseline review and growth records matched GP-126 exactly. Snapshot through commit including tracing took 89.6 and 55.4 seconds, excluding compilation, fixture generation and reporting. Current-thread allocations were 5.42 and 5.33 GB. Shared process peak was 2.22 GB.

Both runs remained unsettled after five rounds with 19 metering periods and 144 ten-minute service bins. Final pending gate demand was 169,717 and zero respectively, deferred demand 690,541 and 279,294, residual 1,051 and 15, with 1,372 and 946 spillback risks. Service excess was zero and unserved shopping below 0.01 visits in each final estimate. Gate demand can count one journey at several resources. This estimator omits physical spillback. Physical movement, held and stranded vehicles and empirical accuracy are **NOT_MEASURED**.
