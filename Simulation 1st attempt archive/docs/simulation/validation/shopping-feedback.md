# Shopping feedback and recovery

> The metropolitan results below used earlier methods. See the [current bridge comparison](decision-stability.md). Reproducing an older method requires prior agreement and the additional environment setting `MEGABLOCK_HISTORICAL=1`.

[Reference cities](reference-cities.md) · [Original crossing diagnosis](highway-crossing.md) · [Scenario contracts](../../traffic/validation/scenarios.json)

## What changes during one turn?

1. **Start from a compatible estimate.** Start shopping with its own last reviewed travel costs or the city’s free-flow road times and parking costs. The live policy has its own travel-cache key. Earlier frozen-cost records remain readable. Office productivity, wages, shopping prices and variety stay fixed within the turn.
2. **Choose shops again.** Recalculate shopping times after each pressure estimate using shopping departures and returns. These differ from work peaks. Use the same legal shortest-path splits for shopping as the traffic estimate. Shops compete on travel cost, price and variety. Recalculate their service capacity from the current staffing, active floor and parking.
3. **Check the proposed car tours.** Calculate the remaining road and signal service after the proposed work trips. Test the outward and return legs together. A local visit and the statistical share of visitors travelling without a car consume no road capacity. A rejected car visit adds to unmet demand once and generates neither a sale nor a return journey. It can affect the next round of choice and later development.
4. **Review independently.** Price the admitted traffic, compare worker commutes with the 5,400-second daily limit and retain the independent shopping prices for the next turn. Do not equate an estimated allocation with a completed journey.

## How much shopping fits?

[ShoppingRoads](../../../src/Model/ShoppingRoads.cs) uses a frozen signal plan based on the proposed flows. For each directed link and signal movement, scan from midnight backwards. For every remaining interval of the day, the fraction of proposed car demand that fits is bounded by

```text
max(0, service remaining − work demand remaining) / shopping vehicle demand remaining
```

Ignore intervals with no shopping requests and cap the result at one. With constant rates, the extrema occur at period boundaries. This lets a temporary queue drain without borrowing unused service from before the trip. The earliest prototype took the worst ten-minute grant across the whole day. It denied about 1.69 million visits in the connected city, even where spare capacity later in the day could serve a queue.

[AccessRoutes](../../../src/Model/AccessRoutes.cs) propagates the tightest grant along the existing shortest-path graph in both directions. Each origin–shop pair receives one common fraction across all of its paths. This preserves existing route splits, but a small share using a constrained path can limit the whole pair. There is no within-round retry at a different store. Signal timings can also change when the accepted demand is repriced. These are conservative statistical estimates, without physical vehicle or arrival accounting.

Queued capacity protects the actual work service used in each bin, including work carried over from the previous bin. Its independent replay still reports shopping overlap. On severely overloaded links undergoing recovery, a further per-bin check prevents newly admitted shopping cars from using the work reservation.

The road denial figure in the shopping readout is **already included in unmet visits**. Customer totals, basket spending and retail viability use served visits. The game continues to reserve household spending for essential unmet needs. Potential access to a staffed store still differs from a guaranteed visit. No new shopping time cutoff was introduced.

## How does a road reopen?

[EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs) retains the ordinary weight for rising or still-congested prices. A fall greater than the existing 30-second cost tolerance uses at least the existing 50% ordinary update weight only when that departure profile has at most 30 seconds of current delay and the full pass shows no material queue. A zero-weight initial forecast remains unchanged. The check is per direction. A first experiment checked only the midnight backlog. The single-centre review found 1.73 million assignments above the commute budget, so this condition was tightened to check the maximum queue over the whole day.

A large first forecast can otherwise alternate between no traffic and too much traffic. In the first connected trial, more than 23,000 western commuters returned before dropping back to zero. When one link's estimated delay by itself exceeds the entire daily work budget, Adaptive routes now uses the existing [shared work reservations](../../../src/Model/SharedService.cs) on that link for the rest of the solve. The reservation protects the previous admitted shopping profile and assigns workers within the remaining capacity. It never grants employment above the work budget. Queued capacity keeps its existing wider reservation policy. The fractional method keeps its quantity adjustment. The round limits are unchanged.

## First run with feedback

All figures below are planning estimates. No solve settled. The original checks and the [first metropolitan experiment](reference-cities.md#first-metropolitan-experiment) remain available for comparison.

| City | Workers hired | Reviewed mean | Above 90 min | Unserved visits | Of which road denials | Time |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| One centre | 4,409,428 | 77.8 min | 1,380,799 | 681,077 | 681,077 | 110.2 s |
| Four centres | 4,621,330 | 54.1 min | 225,461 | 62,754 | 62,754 | 105.4 s |
| Divided | 3,471,427 | 48.9 min | 158,143 | 385,102 | 23,722 | 54.8 s |
| Connected | 3,480,700 | 47.4 min | 140,512 | 550,856 | 550,856 | 116.5 s |
| Connected repeat | 3,480,700 | 47.4 min | 140,512 | 550,856 | 550,856 | 107.4 s |
| Connected queued | 3,411,951 | 27.6 min | 4,647 | 1,738,775 | 1,738,775 | 126.9 s |

### Crossing and district outcomes

| Layout | Western workers hired east | Cheapest hiring round trip | Western visits east | Hiring overlap with shopping |
| --- | ---: | ---: | ---: | ---: |
| Divided | 0 | Unreachable | 0 | 0.0000 |
| Connected | 9,273 | 26.6 min | 974 | 0.0000 |
| Connected repeat | 9,273 | 26.6 min | 974 | 0.0000 |
| Connected queued | 10,446 | 17.4 min | 32 | 0.0000 |

The GP-131 trace reproduced the same commute review. From an initial proposal of 1,439,182 western workers, the successive updates assigned **0 → 0 → 7,371 → 8,714 → 9,273** across the gap. Final gate demand included 4,946 daily work vehicles and about 136 shopping vehicles in each direction. The western and eastern entrances had no final queue. The earlier forecasts still contributed about 14.1 minutes to the 26.6-minute minimum hiring cost. The trace ran in 113.5 seconds, allocated 6,330 MB and reached a 2,058 MB process peak.

The shopping figures are sensitive to the assumed non-driving share. Of about 116,000 cross-bank visits in both directions, very few generated car requests after admission. The model preserves the statistical non-driving share but does not validate transit or walking routes for those visits. This is a material limitation on an isolated highway crossing.

### Numerical review

| City | Pending | Deferred | Meter residual | Spillback risks | Allocated MB | Process peak MB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| One centre | 0.0 | 894,853 | 155.8 | 1,673 | 6,130 | 2,153 |
| Four centres | 0.0 | 784,043 | 144.0 | 2,440 | 6,369 | 2,153 |
| Divided | 0.0 | 402,088 | 11.2 | 1,292 | 5,375 | 2,153 |
| Connected | 0.0 | 366,072 | 17.9 | 1,187 | 6,329 | 2,279 |
| Connected repeat | 0.0 | 366,072 | 17.9 | 1,187 | 6,329 | 2,279 |
| Connected queued | 0.0 | 33,391 | 9.4 | 98 | 7,058 | 2,279 |

### What improved and what remains uncertain

**Opening the crossing lets western workers take eastern jobs.** The disconnected city offered no such route. Adaptive routes now has 3,324 eligible west-to-east block pairs at hiring and a minimum 26.6-minute round trip. Western employment rises by 9,273. The old frozen-cost comparison had zero crossing workers and a minimum of 701.9 minutes. The road geometry and the 70% shopping car share are unchanged.

**Shopping is a separate outcome.** In the new comparison, opening the crossing increases estimated unmet visits from 385,102 to 550,856. Of these, about 71,968 are in the west and 478,889 in the east. Retail employment falls by about 9,012. The model can also choose a store on the far bank and then be denied road capacity after the allocation. A declined visit does not get another choice in that round. A conservative grant on shared shortest paths can magnify this effect. The experiment does not isolate those mechanisms. Do not interpret the extra unmet shopping as evidence that the actual bridge would harm shoppers.

**There is a regression away from the bridge.** In the single-centre comparison, 1,380,799 assigned workers exceeded 90 minutes on independent review, up from 669,765 in the original solve. The four-centre count also rose from 36,626 to 225,461. Extra hires and falling travel estimates at hiring are insufficient evidence of stability. These five-round runs remain provisional. No parameter or threshold was fitted to the metropolitan outputs.

The repeated connected Adaptive routes estimate matched the first result for the review, district totals, growth, inputs and model settings. The queued run also passes the positive crossing check with 10,446 workers. Its work queue ended empty with deadline excess below 1e-7 and no material overlap with revised shopping. It reports 1.74 million unmet visits. Protecting the work profile in individual bins is much more restrictive than the ordinary end-of-day shopping check. In particular, one tight interval can reduce the whole day's visit fraction. A shorter mean commute is not sufficient to rank the queued method higher.

## Reproduce

Run the regular tests from the project root. Then opt in to the metropolitan comparisons separately. Each solve starts from a newly generated city and commits only in memory.

```powershell
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
& $dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP ("shopping-" + [guid]::NewGuid())
$env:MEGABLOCK_BENCH = '1'
try {
    & $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~ReferenceCityTests
    & $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~CrossingStudy.DynamicBridge
    Get-ChildItem -LiteralPath $env:MEGABLOCK_RESULTS -Recurse -Filter '*.json'
} finally {
    Remove-Item Env:MEGABLOCK_BENCH
}
```

[ShoppingRoadTests](../../../tests/ShoppingRoadTests.cs) covers the store choice, return limit, stale-price guard and reopening pulse. [CrossingStudy](../../../tests/CrossingStudy.cs) retains the frozen GP-128 and separately records live GP-131 in `dynamic-crossing.json`. [ReferenceCityTests](../../../tests/ReferenceCityTests.cs) retains the original GP-126 and GP-127 outcome checks. The `roadDenied` field counts visits, never vehicles. The archived parameter record's `ShoppingFeedback` flag and separate network key identify the new policy. The constants catalogue is unchanged. The GP-114 parity comparison explicitly selects its original policy and keeps its pre-existing digests.

The results use the [GP-126 revision and opening hashes](reference-cities.md#opening-fingerprints) with the working-tree feedback changes. Each estimate uses five rounds of one developing turn, 19 metering periods and 144 ten-minute service bins. Elapsed time spans snapshot creation through commit. It excludes compilation, report writing and fixture generation. Managed allocation is cumulative on the solving thread. Process peak memory includes earlier solves in that test process. Some smaller checks ran on the same host, so compare timings as indicative figures. Pending and deferred totals count gate requests and can include more than one resource per journey. Physical admissions, held and stranded vehicles and empirical accuracy are **NOT_MEASURED**.
