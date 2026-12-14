# Directional queue spillback experiment

## Using spillback in a turn

Choose **City simulation → Spillback + adaptive routes** for **Preview turn** or **Next turn**. The default is **Fractional + spillback + adaptive routes**. Opening or rewinding a map selects that default. The game remembers the selected method on advancement. Switching between spillback and ordinary pricing starts a fresh set of travel expectations. Earlier turn reports retain their original costs and method.

In this experimental mode, a queue that reaches the previous intersection restricts turning into that road. As traffic clears, the road admits more vehicles. The existing adaptive work solver uses these costs to find a bypass and adjust outward and return routes over up to five rounds. Shopping keeps its existing path policy and receives separate delay estimates for the next turn. There is no ten-minute reservation deadline in this mode. The shared road and signal limits apply to the estimated traffic. The final review independently prices the resulting assignments.

**Road pressure** shows peak estimated service use during the last matching round. This ratio uses final grants in each interval because the same waiting request can appear on multiple downstream roads. Select a road to inspect its peak queue against directional storage, whether entry was restricted, and average outward and return delays. Approach costs include queuing at the turn. The movement adds only the [estimated red-light wait](signal-timing.md) beyond that queue delay. The experiments below predate this change. The final check reports blocked roads, waiting starts and queues remaining at midnight. Time costs exclude later waits. Results with material outstanding demand remain unsettled.

### GP-079 and GP-080

The controlled corridor test shows that a usable bypass attracts commuters and lowers the final commute estimate. It also checks upstream blocking with the bypass closed. Turn history tests preserve both the last matching estimate and independent final report across reload.

[Adaptive turn measurements](validation/adaptive-spillback-results.json) cover one sequential .NET 8 Release preview per method per local opening save, with 144 ten-minute intervals per price. Time includes the snapshot, network and route compilation, hiring and pricing, independent check and development forecast. It excludes file loading, JIT warm-up outside the measured call, UI and commit. Managed allocations cover the calling thread. The recorded hashes use the scheme below. Timings are indicative on a shared machine and include any JIT work during the call. Uniform zoning had previously saved ordinary prices. Its adaptive baseline used a warm start and spillback started at free flow. All other runs started at free flow. Demand and routes can change between runs.

| Save | Adaptive / spillback seconds | Spillback rounds | Final blocked road segments | Unfinished vehicles | Settled |
| --- | ---: | ---: | ---: | ---: | --- |
| Uniform zoning, 2002 | 8.16 / 11.44 | 5 | 218 | <0.001 | No |
| Separated zones, 1950 | 1.61 / 1.99 | 1 | 0 | <0.001 | Yes |
| very separated, 1950 | 2.55 / 3.58 | 5 | 289 | 39,135 | No |

The last case had about 20,315 vehicles on roads and 18,820 still waiting to enter. Its final average excludes exposure after midnight. Both concentrated layouts were also unsettled with ordinary adaptive routing. This comparison supports exposing the option for gameplay trials. It does not show greater accuracy or justify changing the default.

To repeat GP-080 use the reproduction commands below with the filter `FullyQualifiedName~SpillbackTests.AdaptiveLayouts`. GP-077 and GP-078 below cover the earlier fixed-demand experiment without adaptive feedback.

## Fractional hiring with spillback

Select **Fractional + spillback + adaptive routes** in City simulation for GP-081 and GP-082. This is a separate trial. It uses the same ten-minute storage model and adaptive work paths as the five-round spillback option, with the [fractional employment allocator](fractional-hiring.md) and up to 30 updates. Preview turn and Next turn use the same cap. The solver may stop early only when the feedback and congestion estimates settle and an independent review of the final demand passes. At the cap it still checks the final commute and reports any remaining inconsistency. Matching retains eligible workers by home, job tier and sector slot. It can reduce a quantity when the traffic it generated puts the commute over budget. Remaining workers can compete for unfilled positions. The ordinary 5,400-second daily eligibility check and the independent final check remain in force. There is no extra congestion price or shared reservation constraint.

The planner computes the unsmoothed cost of the previous allocation on the route shares that generated that demand. It uses this observation to adjust quantities before the new matches are evaluated on updated routes. Inferring the old cost by reversing the smoothing of home-to-job times would mix two different route splits. The combined method keeps the adaptive solver’s 25% delay update. The two spillback options share compatible prior road delay expectations. Contract quantities and detours are recalculated within each turn. The selection, matching diagnostics and final review survive commit and reload.

GP-081 checks a bottleneck, a useful bypass, and a long return leg that puts the forecast near the daily limit. The bypass attracts commuters and reduces independently checked travel time. With the long return, some workers are retained while the tested quantity is reduced. The archive test checks both the method and round history.

[Phase 8E](economic-stability.md) now measures five consecutive rounds of city and neighbourhood outcomes for the early exit decision. GP-089 below records the earlier rule.

### GP-089 · Eight developing turns with up to 30 rounds

`HomeChoiceTests.UniformConvergence` advances the local Uniform zoning save in memory with [joint home and job choice](joint-choice.md) and 35% time valuation. The paired comparison uses one sequence per cap. Both start with 367 blocks and 774,492 residents. The first seven rounds of the opening turn matched on every recorded feedback field except elapsed time. Only the cap changed in the model. The first turn therefore directly tests the extra rounds. Later turns reuse the previous travel estimates and evolve independently, including employment preferences, moves and natural change.

The two mean columns compare independently reviewed daily commutes in minutes at the end of each solve. All other columns describe the 30-round run. The two change columns compare the share of workers changing workplace or employment status during those particular updates **within the same turn**. No construction or migration takes place between updates.

| Year | Mean at 7 | Mean at 30 | Hires below 90 min | Count below 90 min | Unmatched | Change in round 7 | Change in round 30 | Seconds |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 33.71 | 46.30 | 96.89% | 335,871 | 28,444 | 3.24% | 3.59% | 84.63 |
| 2010 | 40.61 | 46.69 | 96.78% | 337,736 | 41,281 | 5.69% | 1.83% | 115.63 |
| 2012 | 38.10 | 44.63 | 96.39% | 351,582 | 27,386 | 5.12% | 2.01% | 61.32 |
| 2014 | 41.69 | 44.94 | 96.50% | 357,493 | 30,314 | 4.32% | 3.41% | 52.08 |
| 2016 | 39.73 | 45.57 | 92.60% | 341,828 | 35,816 | 4.94% | 5.39% | 55.96 |
| 2018 | 40.15 | 42.92 | 98.73% | 369,100 | 35,256 | 3.42% | 3.44% | 63.29 |
| 2020 | 44.28 | 47.82 | 93.94% | 362,275 | 24,620 | 3.02% | 1.90% | 38.99 |
| 2022 | 35.48 | 43.87 | 98.79% | 370,604 | 31,771 | 3.41% | 2.99% | 47.95 |

The next table weights mean commute, the share below 90 and cost error by filled jobs across the eight turns. Counts are averages per turn. Error measures the mean sum of absolute outward and return differences in minutes between the hiring estimate and repricing the final assignment's own demand. It is an internal consistency check.

| Cap | Mean min | Below 90 | Filled | Count below 90 | Unmatched | Vacancies | Error min | Total seconds |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 7 | 39.32 | 95.79% | 348,863 | 334,185 | 48,483 | 76,401 | 6.45 | 221.59 |
| 30 | 45.34 | 96.32% | 366,827 | 353,311 | 31,861 | 58,437 | 3.72 | 519.84 |

The extra rounds produced about 25,770 more hires under 90 minutes on the identical opening city. Across the developing sequence the 30-round model reached both gameplay review ranges every turn. In 2016, however, fewer hires were below 90 minutes than in the seven-round sequence despite more filled jobs. The ending population was 789,880 versus 809,347 at seven rounds. The difference in unmatched workers also reflects changes to the workforce.

**None of the solves settled.** Within the longer runs, average route changes fell from 4.27% at round seven to 2.74% at round 30 and declined in all eight turns. Average assignment changes fell from 4.14% to 3.07% and declined in five turns. Both measures remained above 1% at exit in every turn. The mean absolute change in expected costs on the preceding assignment fell from 94 to 55 seconds. By round 25 assignment changes averaged 2.87%, slightly below the round 30 figure. More time helped the estimates overall, but these results give no guarantee of eventual convergence. Retain the 30-round cap for this experimental method and keep the independent checks.

Measurements used Release builds on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The two original runs read city SHA-256 `1B8564CAB70832D73ED85BF1239800756FC8617C49AF9A2B80EE32B19BFDDBC2`. Each solve uses 600 s bins. The elapsed time includes capture through in-memory commit and excludes compilation, report output, disk save and rendering. Machine load varied, including a test and build overlapping the second 30-round turn. Cumulative test-thread allocations were 2.88 and 7.61 GB respectively. Peak process working sets were 0.31 and 0.32 GB. No metropolitan runtime claim follows from this layout.

Both sequences had zero held or deferred demand, under 0.000002 vehicle equivalents pending at the final check, and under 0.000001 unmet shopping visits. No individual journeys were loaded. Stranded vehicles and empirical accuracy remain unmeasured.

The first 30-round sequence completed and wrote all eight results, then failed the end-of-run check because the live city file had changed. The in-memory benchmark never calls the map save operation. An isolated repeat with a copy of the newer city (SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`) passed the file check and reproduced every recorded simulation field, including all 240 updates. Only timings and memory counters were excluded from the comparison. The repeat took 219.96 s in total, ranging from 23.35 to 35.80 s per turn. Both 30-round runs stayed below the 180 s review threshold on this save.

### Historical GP-082 results with a 14-round cap

These measurements predate [signal timing](signal-timing.md) and the seven-round cap. GP-082 now uses up to 30 fractional updates.

[Saved-layout measurements](validation/fractional-spillback-results.json) compare ordinary spillback with the fractional variant. Each pair uses the same local city hash and free-flow start. Under 90 counts workers with final estimated daily travel strictly below 90 minutes. Turnover measures changes of job or employment status in the final update.

| City | Hiring | Updates | Filled | Under 90 | Mean daily minutes | Turnover | Pending vehicles | Seconds |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Uniform zoning, 2002 | Ordinary | 5 | 335,250 | 333,820 | 35.6 | 10.63% | <0.001 | 26.1 |
| Uniform zoning, 2002 | Fractional | 14 | 348,832 | 316,027 | 45.6 | 7.68% | <0.001 | 36.5 |
| Separated zones, 1950 | Ordinary | 1 | 264,127 | 264,127 | 17.6 | 0% | <0.001 | 2.6 |
| Separated zones, 1950 | Fractional | 1 | 264,127 | 264,127 | 17.7 | 0.64% | <0.001 | 2.4 |
| very separated, 1950 | Ordinary | 5 | 63,194 | 33,505 | 83.0 | 7.68% | 39,136 | 6.2 |
| very separated, 1950 | Fractional | 14 | 68,299 | 35,888 | 100.0 | 6.04% | 61,655 | 13.1 |

**Keep the combined method optional.** Only Separated zones settled under either method. At update five, fractional turnover was 5.1% in Uniform zoning and 2.1% in very separated. Both rose again by update fourteen. Uniform zoning added 13,582 hires while losing 17,793 positions with a commute under 90 minutes. In very separated the fractional result left 196,234 workers unmatched and 370,770 positions vacant. At midnight about 30,455 vehicle equivalents were queued and 31,200 were held outside. Remaining waits are excluded from travel costs, making comparisons uncertain.

One sequential Release .NET 8 run per method per save, ordinary first. Both use 144 ten-minute bins per pricing pass, plus an independent final review. Time covers snapshot creation, network and route compilation, hiring, congestion and development projections, excluding file reads, serialization, UI and commit. Managed allocations on the calling thread ranged from 179 to 460 MB. Shared machine load and JIT varied. The differing update limits affect results and runtime. These are exploratory gameplay measurements. Use the reproduction commands with the filter `FullyQualifiedName~SpillbackTests.FractionalLayouts` for GP-082. The source and city hashes use the scheme below.

## What the estimate means

Every 600 seconds each directed road has one shared allowance for waiting vehicles. The limit is length in metres × two through lanes × 0.14 vehicles per lane metre. A 384 m half-block holds 107.52 vehicle equivalents. A pair of these segments can hold 215.04 before the queue reaches the previous intersection, provided there are no other entries or exits. Mid-block access points remain in the graph.

For every class and movement, keep unmet requests from earlier bins. Infer local starts and ends from the difference between link and turn totals. A road-to-signal arc represents the same movement as the signal-to-next-road arc. Count it once. Share phase service and road discharge across work, return from work, shopping and return from shopping. Replan signals when profile weights change. First enforce available supply, then restrict entry to available space plus departures.

```text
allowed entry = storage − starting queue + departures
ending queue  = starting queue + allowed inflow − departures
```

A reduction on a turning movement applies at both ends. Revisit only affected neighbours after the initial sweep. Share overflow across classes growing their queues, then among their incoming movements in proportion to attempted inflow. Preserve discharge through independent exits. If a queue reaches a trip origin, hold new starts outside. Charge only the time integral of stored and held quantities. Pending downstream requests are never added to waiting stock. An attempt can recur across bins, so only final grants enter the balance.

The estimate retains the free-flow travel floor, applies the existing running-delay formula to served flow and takes the larger of that running penalty and mean queue delay on each road per work direction. Integrate queues by trapezoids over the day. A partial-bin clearance can overstate delay. Midnight exposure is censored. Do not interpret finished requests as observed arrivals or use them to credit a return.

## Scope and limitations

Requests on all links are aligned with departures. There is no propagation time for motion or backward waves, no moving occupancy, no lane blocking across independent turns and no guaranteed vehicle order. All paths within one purpose and direction mix at a road. When supply falls short, reduce grants into downstream queued stock first in graph order, then trip ends, then remaining turns proportionally. This shortcut can bias which trips get through. Reduced grants do not redistribute unused signal service in that interval. Aligned movement totals can support circulation in loops. Road-average prices spread some delay to drivers taking other exits and to traffic passing held origins. Unused directions without work samples receive only the running penalty. Queue location may change individual estimated costs substantially even when total delay barely changes.

The original proportional supply calculation exceeded 192 sweeps on Uniform zoning. A higher bound alone left it too expensive to complete the repeated study within a 160 s test timeout. The local reduction rule and separate backward pass below use a 384-sweep cap per solve and abort on unresolved constraints. GP-027 empirical validation remains **NOT_MEASURED**.

## Original fixed-demand findings and decision

**Original assessment.** The backward storage pass is cheap. Reconciling unserved demand every ten minutes makes the complete calculation too slow for routine use on the busiest save. The change in mean time from introducing storage itself is small, yet the change in who crosses the commute limit is large. There is no independent evidence that this redistribution improves accuracy. The most useful next comparison would reuse the existing period-based forward prices and measure queue reach separately, with the same fork and corridor checks.

### Controlled checks

- A ten-minute pulse of 600 requests reaches a 300-per-bin bottleneck. Unlimited storage leaves 300 in one queue. Three 100 m roads store 28 each, leaving 216 held before entry. The next interval clears all 600. Total waiting remains 50 vehicle-hours, or 300 s per request. Doubling service removes blocking.
- Moving the pulse to 23:50 preserves 84 queued, 216 held and 300 finished at midnight. Two simultaneous feeders over two bins share the last road. Its 28 spaces refill as it discharges 300 again. Each feeder holds 258 outside by midnight.
- At a signal with two exits, 20 of 100 requests clear the slow branch, 28 fit and 52 are blocked upstream. All 100 taking the other exit clear it. This tests discharge, while road-average price attribution remains approximate.

### Saved layouts

One standard turn calculation per opening city, including network compilation and end-of-turn projections. Freeze its final work assignment and served shopping, then compare the existing estimate, unlimited-storage control and finite-storage treatment. All three use the same fixed routes and daily requests. Only the latter two carry outstanding movement requests between bins. Comparisons are independent of rematching. The two congested standard turns were unsettled. Read-only local saves differed in year.

| Layout | Directed segments reaching storage | Segments restricting upstream turns | Mean daily minutes, current / unlimited / finite | Workers crossing 90 min, unlimited to finite |
| --- | ---: | ---: | ---: | ---: |
| Uniform zoning, 2002 | 384 | 384 | 50.95 / 65.76 / 65.92 | 9,842 out, 7,798 in (4.95%) |
| Separated zones, 1950 | 0 | 0 | 17.65 / 17.65 / 17.65 | 0 |
| very separated, 1950 | 106 | 93 | 99.08 / 125.57 / 125.45 | 1,724 out, 5,774 in (9.24%) |

Counts cover the entire day, including approaches to mid-block access points. Eligibility is inclusive at 5,400 s. The two congested saves exceed the 1% review trigger. Their weighted mean absolute directional changes from limiting storage were 164 / 479 s and 633 / 1,360 s outward / return. Budget status changed for opportunities across 234 home and 21 job sites, and 104 home and 18 job sites respectively. The JSON reports counts of jobs per changed home-job relationship, so the same job can appear in several catchments. The very separated save had 183,350 unmatched workers and 357,887 vacant jobs under the frozen assignment. Its commute average covers only 81,182 assigned workers.

No unresolved bins or material end stock. Over the four classes, at most 0.000003 vehicle equivalents remained from rounding and none were held outside at midnight. Peak service and storage excesses were below 1e-9 vehicles. Current metering separately reported 64,042 and 25,939 deferred gate requests and residual offers of 5.86 and 11.38 on the two congested saves. These quantities cannot be interpreted as stranded vehicles. There is no independent physical arrival, travel or unserviceable-demand measurement in this study.

### Performance

| Layout | Standard turn ms | Current / unlimited / finite ms per price | Of finite, backward pass ms | Current / finite MB allocated | Projected extra time for four prices |
| --- | ---: | ---: | ---: | ---: | ---: |
| Uniform zoning | 4,562 | 194 / 1,665 / 1,703 | 15.8 | 7.08 / 9.42 | +132% of turn |
| Separated zones | 1,035 | 35 / 93 / 96 | 3.4 | 3.38 / 7.13 | +23% |
| very separated | 941 | 59 / 93 / 100 | 7.9 | 5.51 / 6.05 | +18% |

All exceed the 10% review trigger. Projection uses four times the difference in median price divided by one standard turn. Actual feedback could change demand and runtime. Single-threaded Release .NET 8, 144 × 600 s. One warm-up per estimator then three rotating-order samples per city. Pricing includes initialization, profiles and per-resource costs. Shared demand aggregation (11–25 ms) and OD matrix evaluation are outside pricing. Backward pass timings include the initial scan and subsequent propagation. Allocations use managed calling-thread bytes. Shared machine load and JIT varied, especially on the first opening turn. Small timing differences are uncertain.

### Reproduction

Run from the repository root with local map files present. The benchmark only reads saves. Compare city and frozen demand SHA-256 values before comparing revisions. [Recorded measurements](validation/spillback-results.json) include raw samples, budget crossings, per-class balances, input hashes and Git HEAD with local changes. The source hash covers sorted relative POSIX paths under `src/Model` and `src/Io` for C# files plus `tests/SpillbackTests.cs`, each followed by a zero byte and contents with CRLF normalized to LF. Local map snapshots are excluded from the repository.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/spillback-review'
dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~SpillbackTests.SavedLayouts
Remove-Item Env:MEGABLOCK_BENCH,Env:MEGABLOCK_RESULTS
```
