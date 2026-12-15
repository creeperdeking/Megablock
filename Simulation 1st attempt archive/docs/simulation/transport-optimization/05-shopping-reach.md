# Step 5 · How far do residents travel to shop?

15 December 2026 · [GP-178](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

## What would a shorter search change?

The [shopping allocator](../../../src/Model/ShoppingAllocation.cs) weighs available slots, travel time, variety and basket prices. Residents can use a distant store when nearer shops fill up. Shopping has its own travel estimates and departure curves. The 5,400-second employment rule applies only to work.

The hypothesis is that a short search could remove many home–shop pairs while leaving most residents able to shop. The review screen asks for at least 50% fewer eligible pairs, at least 99% of baseline visits retained directly and after reallocation, and no loss of any home's last option. Inspect local losses even when total service is unchanged. These are engineering review criteria for further study. They do not set a shopping budget.

The [diagnostic](../../../tools/la-preview/benchmark/ShoppingReach.cs) uses the developing fractional spillback turn with adaptive routes, ordinary detailed searches and live shopping feedback. Every live allocation stays unrestricted. The neutral bootstrap used to set prices is excluded. Each band includes the boundary and uses outward **plus** return seconds, including parking where applicable. A 20-minute outward trip and a 10-minute return fit the 30-minute band.

1. **Measure existing visits.** Sum fractional daily visits in each band and report the visit-weighted mean round trip. The LA opening measures proposed visits before road checks and, if reached, admitted visits after them. Districts measure the final admitted plan. The times are expected costs used for shopping decisions.
2. **Measure potential access.** Count homes with parking-eligible demand, staffed stores with available capacity and legal, priced pairs between them. Track disconnected pairs separately from missing estimates. Count distinct sites involved in any possible non-local trip in either direction. These are potential road search destinations. An area can be both a home and a store.
3. **Replay allocation.** Copy the accessibility bits for each band. Hold prices, travel times, parking eligibility, staffing and floor capacity fixed. Rerun the same store allocation with the restricted copy. Compare with a fresh unrestricted allocation before road admission. Verify demand, sales and vacant capacity at every site. Do not feed these diagnostic rows into road grants, wages, shopping expectations or development.
4. **Account for local effects.** Sum losses at homes losing visits and gains at homes gaining visits separately. Count eligible demand with no local alternative. Also sum each home's demand above the combined capacity it can reach before competition. This last figure is a lower bound on unmet need because different homes can count the same shop. Unmatched and unresolved visits remain separate. Road denials in the live plan are already included in unmet visits.

### Controlled checks

* A nearby shop can serve four of ten requested visits. A farther shop absorbs the other six even though the round trip is 5,500 seconds. Limiting the search to 30 minutes leaves six unmatched. Adding six nearby slots restores all ten.
* Two homes each requesting ten visits can both reach one store with ten slots. Neither has a local shortage considered alone. Together they leave ten visits unmatched, five at each home.
* A return 0.0001 seconds beyond the diagnostic threshold falls outside it. Disconnected, negative and unknown times cannot create visits. Replaying a narrower band leaves the original eligibility bits intact.

## Los Angeles 2019 opening

The opening market had 5,400 residential areas with demand and 5,010 staffed retail areas with capacity. Of their 27,054,000 possible pairs, 10,408 were disconnected and none had unknown prices. Every remaining pair received a positive fractional proposal. This includes tiny shares. A pair count gives each share equal weight regardless of how many visits it represents.

Residents requested 4,996,068 daily visits. Stores offered 2,803,441 slots and accepted 2,803,009 visits before road checks. That left 2,193,060 unmatched and less than 10⁻¹² unresolved. The mean proposed round trip was **36.65 minutes**. All opening times use the cold shopping estimates. The figures below precede road admission.

| Round trip | Eligible pairs | Pairs removed | Original visits in band | Visits after reallocation¹ | Homes losing last option | Possible road destinations |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 15 min | 258,983 | 99.04% | 14.21% | 97.48% | 45 | 5,376 |
| 30 min | 1,746,571 | 93.54% | 45.28% | 99.70% | 17 | 5,419 |
| 45 min | 4,770,509 | 82.36% | 71.70% | 99.81% | 12 | 5,424 |
| 60 min | 8,487,958 | 68.61% | 86.65% | 99.91% | 3 | 5,433 |
| 90 min | 15,397,308 | 43.06% | 97.15% | 99.93% | 0 | 5,436 |
| 120 min | 20,349,097 | 24.75% | 99.39% | 99.96% | 0 | 5,436 |
| Unrestricted | 27,043,592 | — | 100% | 100% | 0 | 5,436 |

¹ Total visits in the restricted allocation divided by total visits in the unrestricted allocation. Residents and shops can change. This fraction can remain high even when some homes lose access.

### Who loses visits?

| Round trip | Demand with no option | Shortfall before competition² | Losses at affected homes | Gains elsewhere | Net loss | Largest loss at one home area |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 15 min | 14,620 | 72,617 | 337,894 | 267,268 | 70,626 | 1,456 |
| 30 min | 4,785 | 10,947 | 148,565 | 140,134 | 8,431 | 999 |
| 45 min | 3,914 | 6,572 | 83,309 | 78,019 | 5,289 | 861 |
| 60 min | 462 | 4,963 | 52,050 | 49,491 | 2,559 | 490 |
| 90 min | 0 | 939 | 17,601 | 15,627 | 1,974 | 405 |
| 120 min | 0 | 0 | 5,526 | 4,475 | 1,051 | 62 |

² Includes demand with no option. This compares local capacity with **all** eligible requests. Losses and gains compare service against the unrestricted allocation, which already leaves substantial demand unmet. Values are daily visits rounded independently. The largest numerical residual in any replay was 0.000102 visits.

At 30 minutes the city loses only 0.30% of total service, yet 17 home areas lose all access. At 90 minutes every home has an option but some lack enough capacity even if no neighbours compete. Only the 120-minute band retains 99% of original proposed visits. It removes less than a quarter of pairs. **No tested band passed all three review criteria.**

### After the unrestricted road check

The road check denied **6,860** additional visits. The resulting estimate was 2,796,148 served, 2,199,920 unmet including those denials, and less than 10⁻¹² unresolved. The mean admitted round trip was **36.65 minutes**. All 27,043,592 pairs still had some positive visits. The shares of admitted visits within 15, 30, 45, 60, 90 and 120 minutes were 14.23%, 45.30%, 71.68%, 86.64%, 97.15% and 99.39% respectively. These shares describe the unrestricted plan. Restricting destinations could change routes, grants and congestion.

### Where the opening spent time

| Stage | Seconds | Cumulative managed MB |
| --- | ---: | ---: |
| Staffed retail allocation excluding the diagnostic | 8.65 | 434.2 |
| Shopping road loads | 96.50 | 2,074.5 |
| Shopping path grants | 53.19 | 878.0 |
| Service limits and road bookings | 0.75 | 593.0 |
| Diagnostic before road admission | 18.70 | 39.9 |

The [road calculations](../../../src/Model/AccessRoutes.cs) reuse a shortest-path policy per destination. They spread requests along shared paths and check the limiting grant on both legs. Even at 30 minutes there are 5,419 potential destinations in the two directions combined, down only 17. Fewer positive pairs can reduce the cost of collecting requests and reading out grants. A destination can still require a network sweep even if just one origin remains. The diagnostic measures potential destinations and unrestricted stage costs. It cannot infer an elapsed speedup from pair counts.

## Districts after feedback

Both unrestricted district fingerprints matched the detailed controls from [step 3](03-directional-transfers.md#sha-256-records). The suburban district settled after eight updates. The dense district remained unsettled after 30. These isolated districts exclude shops and customers outside their boundaries, so their travel distributions cannot stand in for the whole city.

| Final unrestricted plan | Suburban | Dense |
| --- | ---: | ---: |
| Active residential / retail areas | 47 / 45 | 294 / 280 |
| Eligible pairs | 2,115 | 82,320 |
| Requested visits | 63,317.304 | 272,295.434 |
| Served visits | 32,754.181 | 158,390.334 |
| Unmet visits | 30,563.124 | 113,905.100 |
| Mean round trip | 16.01 min | 19.60 min |
| Preview time after loading | 3.140 s | 47.481 s |
| Process managed allocation / peak working set | 236.9 / 236.0 MB | 4,850.6 / 676.1 MB |

Both districts used all available retail slots with zero unresolved visits and zero shopping road denials in the final plan. Reviewed pending demand was queued and below 5 × 10⁻⁹ vehicle-equivalents in each district. Held demand, residual offers and deferred demand were zero. The dense review flagged 58 blocked roads.

| District | Round trip | Eligible pairs | Original visits in band | Losses at affected homes | Largest loss at one home area |
| --- | ---: | ---: | ---: | ---: | ---: |
| Suburban | 15 min | 724 | 51.02% | 2,003.3 | 196.8 |
| Suburban | 30 min | 1,915 | 95.28% | 190.6 | 29.3 |
| Suburban | 45 min | 2,111 | 99.92% | 7.5 | 4.4 |
| Dense | 15 min | 17,230 | 33.18% | 20,870.8 | 522.2 |
| Dense | 30 min | 62,144 | 87.28% | 2,414.1 | 76.9 |
| Dense | 45 min | 80,930 | 99.49% | 83.5 | 5.5 |

Every replay filled the same total number of slots. Losses at some homes were offset by gains elsewhere. Every home retained an option, and all 47 suburban and 294 dense potential road destinations remained. At 60 minutes and above both districts retained every eligible pair and reproduced the original allocations.

## Decision

**Keep shopping unrestricted.** A shorter search would change which neighbourhoods can shop. Even when nearly all visits can be reallocated, that does not establish that the same residents are served or that the roads can support the new trips. No restricted shopping policy was applied to gameplay or to a feedback round.

For step 6, measure how often a destination's paths, costs and capacity grants actually change between rounds. Test whether unchanged parts of the road calculation can be reused. Include both legs and changes caused by commuters sharing roads with shoppers. Compare against full recomputation before using any shortcut.

## Reproduce

Run separately at the project root. Both district commands complete ordinary previews before the diagnostic replays. The metropolitan command stops at the opening market or the 600-second cancellation guard. The profiler measures the LA replays inside the opening. District replays run after the preview timer stops. Process allocations include diagnostics. No city is saved.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
$run = "tools/la-preview/benchmark/run.py"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~ShoppingReachTests|FullyQualifiedName~MarketStageTests.WorkBoundsKeepShoppingAndUnknownAccessSeparate"
python $run --preview --shopping-reach --suburban --fingerprint $city
python $run --preview --shopping-reach --district --fingerprint $city
python $run --preview --shopping-reach $city
```

One cold run per input, .NET 8.0.34 X64 Release, single-threaded solver, 144 intervals of 600 seconds. The city, library and district inputs use the [step 3 SHA-256 records](03-directional-transfers.md#sha-256-records). Model and IO SHA-256 `194b27e925e5f9eeca07e569fa42b3ddcad9be45998c6172705f8ce88ae946e3`. Benchmark DLL SHA-256 `B26FE8A32B4CE514B918A95E9003E405D0113AD02B2B59978CA53A59BA2096B6`.

The LA opening market finished at 519.38 s. The last row check brought the total to 520.58 s after loading, including 18.70 s of pre-admission diagnostics. Cumulative managed allocation was 21,831.4 MB and peak working set was 5,981.1 MB. Tests and a game build overlapped some initial preparation. The run stopped before feedback pricing. Full-city congestion, settlement, unfinished queues and total turn time remain unmeasured. These planning estimates do not load physical journeys. Independent empirical validation remains open.

The .NET game build completed with zero warnings and errors. All 96 selected live and analytical checks passed, including the four [shopping cases](../../../tests/ShoppingReachTests.cs), the existing accessibility and route studies, supply and storage checks, and registry validation.
