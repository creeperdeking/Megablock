# Step 6 · Reuse unchanged route costs between rounds

15 December 2026 · [GP-179](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

## What actually changes?

The [live turn](../../../src/Model/EmploymentFeedback.cs) computes congestion on the current assignment and observes what workers would pay on their actual route shares. It updates expected costs, revises the route shares and clears the market again. The detailed work detour trees are built once at the first routing decision. Repeated rounds already reuse their geometry. The opportunity here is to reuse the value of the remaining path from a road or junction to a destination, called a suffix.

The hypothesis is that a local change leaves enough suffixes unchanged to offset the cost of checking them. The review target is at least 10% less time in observations, work updates, expectations with shopping prices and shopping path grants combined, in each district, without a slower preview. Require identical outcomes and retain the independent final commute check.

## How the opt-in experiment works

The [cache](../../../src/Model/RouteChanges.cs) belongs to one solve. It compares current gate inputs with snapshots from the previous sweep, using exact equality. Work observations, expectations and the weights for switching routes have separate histories, each split by peak. General work accessibility, shopping times and shopping road grants also have independent histories. The first pass through a tree always computes every value. An absent destination has to start again if it missed a pass.

* **Work.** Each [tree](../../../src/Model/WorkTree.cs) is visited from its destination outward. Reuse a value only when its own road, applicable turn and downstream value are unchanged. A change propagates upstream until a recalculated result is equal again. Apply the same dependency rule to the minimum response weight along each path. The [directional update](../../../src/Model/WorkDirection.cs) still applies the current share, checks parking and evaluates both direct and detour options.
* **Shopping and general access.** The [shared policy](../../../src/Model/AccessRoutes.cs) can split traffic across tied paths. Check every outgoing road, every applicable signal phase and every successor before reusing a weighted cost or limiting grant. Both legs contribute to shopping admission. Changes to demand, work reservations or allocation can affect service even with unchanged prices. Recompute the road loads and grants from current requests, then reuse only unaffected calculations along paths. If every grant is one, the ordinary [admission check](../../../src/Model/ShoppingRoads.cs) already skips the path sweep.
* **Storage.** Retain at most 64 MiB of suffix values per solve. Input copies, flags, dictionaries and array headers are additional. Use full calculations for rows beyond the budget. Neither a saved turn nor a reused road graph carries cached prices into another solve. Each updated assignment and every new price table is published as usual.

## Controlled checks

* Two equal routes meet at a signal. A 30-second change on one phase adds 15 seconds to the average outward cost. Its 60% grant limits the whole tour. A separate 40-second return delay and a 40% return grant then affect the reverse direction. A shared exit changes while the destination is inactive. Reopening must pick up its 20% limit. Removing the delays and limits restores the original result.
* A single changed branch affects its own upstream costs while independent branches keep their values. Check ordinary and memory-mapped trees, in-place changes, recovery, both sums and minima, and the zero-budget fallback.
* The live bridge edit compares all home–work costs, shopping times, employment, expectations, feedback summaries and independent review against full recomputation. An isolated employment district gains crossing hires when the missing exit opens. Its previous cache must not survive the edit.

## How often was a value reusable?

In the unrestricted districts both branches of a tied route can see a different delay when either direction changes. A different downstream cost can invalidate many upstream values. Conversely, a change to an unused gate has no effect on a particular route. The third and fourth columns count the cases where recalculation of a previously stored suffix could be skipped. Both directions are combined. The count excludes initial calculations, including the first observation of each new detour.

| Calculation | District | Reused / checked | Reused | Gate inputs changed |
| --- | --- | ---: | ---: | ---: |
| Observed work costs | Suburban | 105 / 274,327 | 0.038% | 49.93% |
| Observed work costs | Dense | 1,414 / 23,077,585 | 0.006% | 61.02% |
| Expected work costs | Suburban | 37 / 256,312 | 0.014% | 52.07% |
| Expected work costs | Dense | 1,115 / 22,672,577 | 0.005% | 62.14% |
| Shopping times | Suburban | 1,842 / 161,952 | 1.14% | 52.99% |
| Shopping times | Dense | 34,863 / 10,569,166 | 0.33% | 62.69% |
| General work accessibility | Suburban | 1,842 / 161,952 | 1.14% | 52.96% |
| General work accessibility | Dense | 34,863 / 10,569,166 | 0.33% | 63.02% |
| Work response weights | Suburban | 256,312 / 256,312 | 100% | 0% |
| Work response weights | Dense | 18,854,111 / 22,672,577 | 83.16% | 0.50% |

Gate comparisons include roads and turn slots, even unused slots. A general work or shopping input is the pair of directional delays. For a selected work path the comparison is directional. Both district runs always granted every shopping request that reached road admission. There were no path grant sweeps to time. The tied-path fixture exercises that branch, but the district results give no evidence of a grant speedup on LA.

The cache held 1,628,352 bytes of suffix values in the suburban district and 30,454,648 bytes in the dense district. Both fit the budget. At LA size even a single paired delay per road node per destination would take about 4.33 GB for one set of general prices (47,962 × 5,638 × 16 bytes). Coverage under a fixed budget would be much smaller.

### Follow-up experiment

The first measurements identified one unusually stable input, the response weight used to adjust route shares and hiring. The follow-up tests the same speed and outcome criteria with a different implementation. When every gate in a direction has response one, the minimum on every route must be one. Skip that calculation entirely. Otherwise compute the minimum alongside the cost in one traversal of the same tree. This needs one extra scratch value per directed road per peak with nonuniform weights. It retains no per-destination cache and leaves the shopping, observation and final review sweeps unchanged.

## Measurement protocol

Each study used two independent cold previews per configuration and district, in the order full, experimental, experimental, full. Each preview ran in a new process. Timings start after loading the input and end after final review and development. Fingerprinting runs separately. The review time sums route observations, expectations with shopping costs, first and recurring work updates and any shopping path grants. These stages include writing results and changing shares. Initial graph construction, detour search, congestion pricing, road loading and market allocation are outside this sum and included in preview time. Stage allocation is cumulative managed memory. The two repeats are a screen and cannot resolve small differences reliably.

### Selective cache

| District and mode | Review seconds, runs 1 / 2 | Mean review seconds | Mean preview seconds | Mean stage allocation, MB |
| --- | ---: | ---: | ---: | ---: |
| Suburban full | 0.2584 / 0.1915 | 0.2250 | 3.158 | 3.816 |
| Suburban cache | 0.2484 / 0.1921 | 0.2203 | 3.090 | 5.927 |
| Dense full | 3.8629 / 4.7581 | 4.3105 | 49.627 | 121.674 |
| Dense cache | 4.6767 / 5.6724 | 5.1746 | 51.522 | 153.637 |

The cache cut mean review time by 2.1% in the suburb. In the dense district it increased mean review time by **20.0%** and allocated an additional 32 MB in those stages. Checking dependency chains still required reading the trees and the shared policies, even when the arithmetic could be skipped.

### Single price and response pass

| District and mode | Review seconds, runs 1 / 2 | Mean review seconds | Mean preview seconds | Mean stage allocation, MB |
| --- | ---: | ---: | ---: | ---: |
| Suburban full | 0.3897 / 0.2041 | 0.2969 | 4.673 | 3.816 |
| Suburban joint | 0.2906 / 0.2381 | 0.2644 | 4.045 | 3.816 |
| Dense full | 5.2641 / 3.8398 | 4.5520 | 51.217 | 121.675 |
| Dense joint | 3.3376 / 3.5174 | 3.4275 | 42.475 | 121.731 |

Both repeats gave the same counts. All 16 suburban directions across eight updates had unit weights. All 60 dense directions across 30 updates required the combined calculation. Across the full solve the suburb fell from 1,226,343 to 933,415 work-tree link visits (23.9% fewer). The dense district fell from 100,477,072 to 77,022,682 (23.3% fewer). This counts visits during tree calculations. The set of roads available to commuters stayed the same.

The mean review time fell 11.0% suburban and 24.7% dense. Both means cleared the screen, but the suburban comparison reversed between repeats. The first dense control was also slower in unrelated stages. Congestion pricing took 11.10 s in that control versus 7.02 s in its paired run. In the reversed pair it took 7.72 s full versus 7.84 s joint. In that closer pair the first and recurring work updates together went from **2.3833 to 2.0517 s** (13.9% less). Combined review time fell 8.4%. Complete previews took 44.20 and 43.66 s respectively. The link counts are stronger evidence than the mean wall-clock differences.

## Outcomes and decision

All 16 previews matched their respective [detailed fingerprints](03-directional-transfers.md#sha-256-records). Those checks cover directed costs, hiring, shopping allocations, expectations, round summaries, census, development and final review. The bridge fixture separately compares all pairwise shopping times.

| Final estimate | Suburban | Dense |
| --- | ---: | ---: |
| Feedback updates | 8, settled | 30, unsettled |
| Assigned workers | 32,872.893 | 399,649.504 |
| Unmatched / unresolved | 72,655.948 / 0 | 33,026.019 / 21,150.200 |
| Mean daily commute, seconds | 1,082.555 | 1,333.324 |
| Served / unmet shopping visits | 32,754.181 / 30,563.124 | 158,390.334 / 113,905.100 |
| Pending at review, all queued | 4.18 × 10⁻¹¹ | 4.27 × 10⁻⁹ |

Neither district had departures, held demand, deferred offers or unresolved metering at review. The dense review flagged 58 blocked roads. This remains a planning estimate. No physical journeys were loaded. Independent empirical validation and a full LA feedback run remain unmeasured.

**Keep the general cache off.** Its checks buy little when most road costs change. Retain the single-pass variant as the candidate for a larger test. It eliminates a traversal without retaining a second set of paths. Gameplay still uses the original detailed calculation.

The next useful measurement is a combined trial of the [fixed directional transfers](03-directional-transfers.md) for initial detours and the single price and response pass for later updates. Compare each and both together, keeping [hierarchical merging](04-transport-areas.md) optional and [shopping unrestricted](05-shopping-reach.md). Separate effects of first-time routing from recurring costs. A smaller work update alone cannot meet the metropolitan turn target.

## Reproduce

Use the project root and a Release build. Each benchmark process loads an isolated copy of the same 2019 city. Run the full and selective previews in alternating order. No city is committed.

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~RouteChangeTests"
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --nologo -v q
$dll = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
foreach ($study in "--route-changes","--joint-response") {
    foreach ($area in "--suburban","--district") {
        foreach ($selective in $false,$true,$true,$false) {
            $options = @("--preview","--fingerprint","--ten-minutes",$area)
            if ($selective) { $options += $study }
            dotnet $dll @options $city
        }
    }
}
```

Local Release runs used .NET 8.0.34 X64, one solver thread, 144 intervals of 600 seconds and the 600-second cancellation guard for each process. The city, library and isolated district inputs use the [step 3 hashes](03-directional-transfers.md#sha-256-records). Each study used its own full controls. The follow-up build retains the cache switch and adds a separate joint calculation.

The game project built with zero warnings and errors. All 104 selected live and analytical checks passed, including eight [route update cases](../../../tests/RouteChangeTests.cs), the earlier transport studies, supply and storage checks and scenario registry validation.

| SHA-256 record | Digest |
| --- | --- |
| Cache model and IO | `692724ffb1c96d4cc742c839a0a4d9bde4d8486b1c2b7535b5088b0e8dbfd913` |
| Cache benchmark DLL | `1E301BB4EE0DC6CB0948564300BAD544F61481967EB340C848066F0ABDA72D99` |
| Follow-up model and IO | `c2812be44daa45b46b7ddc67101a569710a30d5a877f32b3d583212598ceb1e7` |
| Follow-up benchmark DLL | `C0C32972E289F1BEA547120B4545489F48885332D680B186263BE63CA2565C9C` |
