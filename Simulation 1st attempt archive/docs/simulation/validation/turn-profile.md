# Unresolved workers and metropolitan runtime

[Handbook](../README.md) · [10E and 10F](labour.md) · [Test contracts](../../traffic/validation/scenarios.json) · [Observer](../../../tests/TurnProfile.cs)

GP-142 investigates two questions with the current developing turn. Do the workers still waiting at the end represent a shortage of worthwhile jobs? Where does the 2,000-block forecast spend its time? The probe reads the existing fractional hiring, adaptive routes, spillback and shopping calculation. It preserves the combined 5,400-second eligibility test and the separate final price review.

## Why workers remain unresolved

A **pay refusal** means even the best feasible offer did not meet the worker's reservation pay. This group is part of unmatched workers. A different case arises when a worker would take the best job but gets an offer paying less. The market can return that position after the final auction for the tier. This leaves an **unresolved** applicant. No extra wages, traffic or departures result from the refused offer.

The larger source in the connected district is the order of operations.

1. [FractionalHiring](../../../src/Model/FractionalHiring.cs) reserves incumbents and allocates remaining job slots. This can temporarily give a large share of western residents a job across the bridge.
2. [WorkDirection](../../../src/Model/WorkDirection.cs) propagates the slowest response on a route when estimated and observed delays diverge. [WorkNetwork](../../../src/Model/WorkNetwork.cs) takes the smaller of the two leg responses. Each growing home-to-job quantity is cut back **after** competition. The vacancy is restored and the worker is marked unresolved.
3. One retry allows only fully responsive routes. Even a route with a response just below one is ineligible for this retry. Both previously unmatched and deferred applicants can compete, so subtracting gross retry hires from gross deferrals would give the wrong answer.
4. [ReservationWages](../../../src/Model/ReservationWages.cs) limits each actual offer to the pool still willing to take it. [WorkAccess](../../../src/Model/WorkAccess.cs) carries pending mass into lower requirements, capped by remaining workers. Tier totals can overlap. The counter resets with each new assignment.

**Accounting bound.** Subtract every pay trim and every ordinary allocation residual, including retry residuals, from the final unresolved total. Clamp at zero. This is a conservative lower bound on the portion originating in the slowdown. For each tier the pending calculation takes a maximum with earlier pending mass and caps it by remaining workers. It cannot create more mass than the sum of the sources. The probe checks the bound, the final pending total and the worker and job accounts.

### One million residents, 200 blocks

| Connected round | Unresolved | West residents unresolved | Minimum due to slowdown | Gross pay trims | West to east hires | Morning work vehicles/h on ramp |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 26 | 106,741 | 102,269 | 97,709 | 9,032 | 9,680 | 1,807 |
| 27 | 103,495 | 99,472 | 95,877 | 7,617 | 11,446 | 2,137 |
| 28 | 34,483 | 32,554 | 28,514 | 5,968 | 9,708 | 1,812 |
| 29 | 98,713 | 96,875 | 93,377 | 5,335 | 11,915 | 2,224 |
| 30 | 25,881 | 24,175 | 21,365 | 4,516 | 9,382 | 1,751 |

In the last five rounds **at least 91.2%** of unresolved mass came from the slowdown. These are repeated estimates. The ordinary allocator and retry together contributed under 0.01 worker across the whole window. The divided arm had effectively zero pending at round 30 and 148,145 unmatched workers. Both arms reached the 30-round ceiling. Neither settled.

**The road constraint is credible.** The crossing has 5,400 vehicles/h in each direction but each mandatory ramp allows 1,800. The test verifies the estimated work requests against the two ramps and highway on each leg. At 80% attendance, 80% driving and 1.2 occupants per vehicle, a peak hour with 35% of morning departures requests 0.1867 vehicles per daily hire. About 9,643 hires use the nominal peak-hour ramp capacity before shopping, signals, the feeder grid or queuing. This is a scale check, never a hard worker ceiling. The opening assignment alone asked for 171,646 west-to-east hires or 32,041 vehicles/h. In rounds 27 and 29 the ramp demand again exceeded its nominal rate and respectively 6,095 and 6,973 citywide assignments went over budget on review. The evidence cannot isolate a single causal road.

**The unresolved count is too large to interpret as recoverable hiring.** On round 30, at most 25,847 of the 25,881 unresolved workers had a compatible, worthwhile vacancy at the frozen hiring and review costs. Just 2,377 had such a possibility on the same bank at hiring prices. Only 1,118 had one on any fully responsive route. This screen uses the most favourable remaining worker ranks by skill and parking-adjusted openings. The counts overlap, homes can be looking at the same vacancy and adding hires would change congestion. None of these numbers is a grant.

On this map, another ordinary allocation pass would address almost none of the problem. The more promising investigation is to let new proposals compete for the same corridor before employers give away their vacancies. Allow local alternatives to compete in that same calculation. Keep pay eligibility, capacity and independent repricing. A position that really cannot be reached at acceptable cost should remain vacant. Numerical uncertainty should continue to block a false settlement or a departure.

## Ten million residents, 2,000 blocks

Two runs used the connected city. Each stopped after two feedback updates. The seed precedes the first update. In each row the network prices the demand generated by that row. No economic close was applied.

| Checkpoint | Assigned | West to east hires | Unresolved | Due to slowdown, lower bound | Pay trims before overlap | Unserved visits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Opening seed | 4,318,128 | 1,386,714 | 239,073 | 0 | 239,073 | 1,639,357 |
| First update | 2,687,997 | 74,638 | 771,379 | 532,738 | 238,640 | 832,144 |
| Second update | 2,505,987 | 5,452 | 659,832 | 485,126 | 174,706 | 753,779 |

**The two mechanisms can be separated closely.** The seed has no coordinated growth limit. Almost the entire residual comes from the actual offer failing the pay test after provisional allocation. In the first update there are 538,675 pending applications after the retry and before the pay check across tiers. So 532,738–538,675 of the final 771,379 originate in the slowdown and 232,704–238,640 in the pay check, allowing for rounding and under 0.001 from ordinary allocation. No allocation reached its 48-pass cap. There were also 1,483,479 unmatched workers, including 682,382 whose best offer paid too little. These people are separate from the 771,379.

**The metropolitan slowdown is widespread.** Only 6.2% of first-update gross deferrals crossed the gap in either direction, falling to 0.74% on the second. Solving the bridge alone would miss most of the metropolitan problem. A useful separate experiment would assign willing applicants to realistic pay ranges before clearing positions, then check whether rejections and vacant affordable jobs fall. Keep one reservation distribution across competing offers and protect the job and skill accounts.

### Where time goes

| Stage | First run | Repeat with late-sweep counters | Supply and storage checks, first run | Market hiring through payroll, first run |
| --- | ---: | ---: | ---: | ---: |
| Cold opening and first congestion price | 77.9 s | 84.6 s | 61.3 s | 1.91 s |
| First update, including detours and reprice | 46.8 s | 47.6 s | 29.8 s | 1.12 s |
| Second update and reprice | 11.1 s | 9.7 s | 1.9 s | 0.70 s |

The first repriced update took **124.7 and 132.1 seconds cumulatively**. The earlier GP-141 observation was 196.6 seconds. Timing varies on this machine. There was no solver optimization between these observations. The first two prices used 94.4 and 98.5 seconds of the cumulative times, including 91.2 and 95.1 seconds in the forward supply and backward storage checks. The first run also spent 6.2 seconds compiling the graph and shortest paths, 6.3 seconds on the first detour search and 4.4 seconds on shopping road admission through the first update. Market hiring in the table includes participation, fractional retention, allocation, coordination, retry, pay checks and payroll. Opening preparation also includes two preliminary assignments taking 2.6 seconds combined.

The cold seed estimated 258,853 peak morning work vehicles/h on the west entry ramp alone. Many other links also became overloaded. In [SpillbackStudy](../../../src/Model/SpillbackStudy.cs), reducing a movement can leave a shortage at the next road. A blocked road can require another reduction upstream. Each ten-minute bin can revisit the same roads many times across four demand classes. The opening price had 10,170 full roads and 1,590,635 estimated vehicles left at midnight. The first and second updates had 1,611 and 74 full roads. The second update is much cheaper but represents far less assigned activity. It cannot be extrapolated to all 30 rounds.

| Price | Forward road checks | Backward road checks inside the repeated sweeps | Forward checks after sweep 64 | Fraction of forward cuts after sweep 64 |
| --- | ---: | ---: | ---: | ---: |
| Seed | 118,277,687 | 48,556,757 | 66.53% | 0.0934% |
| First update | 71,677,969 | 576,601 | 54.80% | 0.1966% |
| Second update | 12,545,101 | 7,790 | 54.53% | 0.0010% |

These counters measure road examinations in the active lists, excluding the initial whole-network storage scan and separate path cleanup. The repeat summed local movement grants at sweep boundaries, including the final reconciliation. A cut is a reduction in a local grant. The same request can appear on many movements. The metric cannot certify that a small cut is safe to skip or that a given percentage of checks costs the same percentage of time. The opening reached the 384th supply sweep in 22 bins. The final supply path cleanup took just 0.68 s on the first run.

**Suggested experiment.** First reduce the unrealistic cold-start demand spike with a capacity-aware initial estimate on shared approaches, keeping denied demand explicit and testing departures, hiring, visits and both banks. Separately profile earlier exact reconciliation or a more selective schedule of affected movements on frozen inputs. Keep the existing service, storage and balance tolerances and independently reprice every candidate change. Simply dropping late passes would leave unverified local deficits.

## Scope and reproducibility

Two local .NET Release runs per layout, single-threaded solves, no player saves. The second run also checked the crossing and sampled movement grants. In both runs the district pair reproduced all 60 feedback records apart from timing, both independent reviews and both development totals from [the 1.1 study](labour.md). Metropolitan assignments, tier records, spillback summaries and measured economic outcomes agreed across the two probes. The first update's economic outcome matched the earlier GP-141 result. No comparison solver or policy override ran. The full metropolitan comparison and empirical accuracy remain unmeasured.

Timing starts at snapshot creation and ends at each observer before report serialization. District totals through the last observation were 12.9 and 17.2 s connected, 5.6 and 9.8 s divided. Timings include instrumentation, runtime warmup and pauses, excluding the final economic close. The metropolitan probe allocated about 2,526, 1,672 and 405 MB on the calling thread in successive stages. Peak process working set was about 2.33 GB. These measure different things. Metropolitan queued and held estimates were 934,859 and 655,776 at the opening, 39,425 and 5,653 on update one, below 1e-7 and zero on update two. District final queues were below 1e-8 with zero held. Maximum measured service excess was below 2e-10. No deferred gate offers or metering residual at the three metropolitan checkpoints. These are statistical travel estimates.

Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Catalogue 1.1.0 and age schedule hashes are in [the 1.1 measurement notes](labour.md#measurement-and-reproduction). The [GP-133 opening hashes](decision-stability.md#measurement-and-reproduction) match the connected and divided district and connected metro. The test assembly implements partial observation methods. The game compiler removes the calls.

Set MEGABLOCK_RESULTS to an empty scratch directory in a fresh PowerShell session. Use the same input directory only for reading after a run. Reports include input.json, round-0.json for the seed, round-1.json onwards and close.json for completed district solves.

```powershell
$env:MEGABLOCK_BENCH='1'
$dotnet='C:/Program Files/dotnet/dotnet.exe'
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~TurnProfileTests.District
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~TurnProfileTests.Metropolitan
```
