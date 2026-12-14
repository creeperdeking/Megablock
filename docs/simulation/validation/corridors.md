# Sharing road capacity during hiring

[Handbook](../README.md) · [Employment](../systems/employment.md) · [Previous measurements](turn-profile.md) · [GP-143 to GP-145](../../traffic/validation/scenarios.json)

## Decision

Use capacity-aware hiring for the opening estimate (10G) and every subsequent update (10H) of the live developing fractional spillback turn. Share the first road grants proportionally across competing skill groups. Keep the 90-minute daily hiring rule, willingness to work, travel preferences, adaptive route choice, shopping feedback and independent review. This improves the bridge experiment and the metropolitan opening. **Settlement and a three-minute metropolitan turn remain open.**

## What happens to an offer

1. The ordinary market makes tentative offers, including saved job priorities, skill and sector limits, parking and the worker's pay test. All tiers finish bidding before any tier takes a scarce road. These quantities have no committed wages, shopping demand or population effect.
2. [CorridorBudget](../../../src/Model/CorridorBudget.cs) sends those bids down the actual route trees in both directions. Each directed road has one joint budget. For every applicable departure window, outward and return vehicles weighted by their fractions in the window must fit the service available through the next bin, capped at midnight. [WorkQueue](../../../src/Model/WorkQueue.cs) compiles the inequalities once for unit service. Signals, storage and retail are evaluated later. Planned waiting earns no extra time charge.
3. Each overloaded road offers all users the same fraction of their requests. A match gets the tightest fraction across both legs and every used route branch. This conservatively preserves the route split on which the offer was priced. A driver cannot use half an outward trip and an entire return. The default 1,800 vehicles/h ramp, 12 bins covering the 70% two-hour morning peak and one extra service bin allow at most 3,900 / (0.70 × 0.5333…) ≈ 10,446 daily hires. This is derived from the departure curves and vehicle share.
4. Reload the protected grants to find actual slack. If roads cut bids, discard the provisional payroll and clear the market again. Within each job tier, [FractionalHiring](../../../src/Model/FractionalHiring.cs) reserves the scaled offers and lets other qualified applicants compete for open slots on routes with room. Refill bids share remaining service proportionally. If that cuts offers and leaves candidates for open jobs, allow one further simultaneous refill. The spare passes follow the existing highest-requirement-first order. A later pay refusal or a changed applicant pool can leave reserved room unused until the next round. This bounded procedure does not guarantee maximum employment.
5. Calculate earnings, shopping and behaviour from the cleared quantities. The independent reprice checks the road inequalities on reloaded work flows and estimates delay from combined demand, signals and spillback. Shop admission still uses the separate [shopping road calculation](../../../src/Model/ShoppingRoads.cs). The one-bin allowance applies to work requests at nominal road service. It does not guarantee a one-bin delay at a congested junction.

The 10E response still moderates detours and release of retained work. Explicit road competition replaces the post-allocation growth hold. Version 1.2.0 adds a warm-start key suffix, so earlier delay histories cannot seed this solve. Archived values and their recorded methods stay intact.

The saved `CorridorReport` shows proposed hires, oversubscribed directed roads, initial quantities withheld, gross cuts on retries and accepted hires. Initial and retry reductions can overlap. They cannot be added to unemployment. Provisional tiers and cleared tiers are separate in the profiling output. A worker with another feasible vacancy after the last simultaneous cut remains unresolved. A worker facing only exhausted routes can remain unmatched. Neither status is proof of departure.

## Controlled district decision

Two 200-block cities with identical opening stocks differ in the second interchange. Both reached 30 updates and **neither settled**. Counts are rounded statistical estimates from the last independent review. The previous connected row comes from GP-142.

| Estimate | Hired | Hired below 90 min | West residents below 90 min | Unmatched | Unresolved | Unserved visits | Mean daily minutes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Previous connected | 349,073 | 349,073 | 104,167 | 119,331 | 25,881 | 0 | 17.0 |
| Divided | 346,056 | 346,056 | 100,000 | 148,217 | 13 | 20,218 | 24.3 |
| Connected | 356,195 | 353,812 | 107,216 | 137,617 | 473 | 0 | 25.5 |

The bridge yields 7,756 additional hires below 90 minutes and eliminates about 20,218 unmet visits. The previous connected estimate had fewer unmatched workers. Of the roughly 25,408 reduction in unresolved workers, only 7,122 correspond to a net increase in hires. Unmatched workers increased by 18,286. These are aggregate changes, not tracked individuals. Both means remain below the 40–75 minute review band.

The connected opening requested 10,446 west-to-east hires after clearing, down from 171,646 previously. In the last five updates gross west-to-east hires stayed at the planning ceiling while 7,691–9,805 of them were under budget. In the final review 8,063 were under budget, down from 9,382 in the earlier connected run. **All 2,383 over-budget hires were west-to-east.** They averaged 3.62 minutes over, with 1,743 within five minutes. The city still gained under-budget employment through better use of local openings. The last five observations had only 0.067% variation in employment but the delay measure varied by 6.07%. Stable bridge quantities do not establish stable travel times.

## Ten million residents and 2,000 blocks

Two connected probes stopped after two repriced updates without development or commit. The opening observer has no independent commute histogram. The earlier observations are the recorded GP-142 run on the identical input. No alternative solver was run.

| Estimate | Hired | Hired below 90 min | Unmatched | Unresolved | West to east | Unserved visits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Previous seed | 4,318,128 | — | 385,653 | 239,073 | 1,386,714 | 1,639,357 |
| New seed | 3,251,878 | — | 1,311,418 | 379,558 | 10,446 | 1,142,253 |
| Previous update 1 | 2,687,997 | 2,145,990 | 1,483,479 | 771,379 | 74,638 | 832,144 |
| New update 1 | 3,226,283 | 2,860,989 | 1,537,094 | 179,477 | 10,446 | 661,459 |
| Previous update 2 | 2,505,987 | 2,502,391 | 1,777,035 | 659,832 | 5,452 | 753,779 |
| New update 2 | 3,222,641 | 3,170,537 | 1,544,705 | 175,508 | 10,446 | 594,324 |

The opening sacrifices some tentative matches. Full roads fell from 10,170 to 4,915 and the midnight estimate fell from 1,590,635 vehicles to 2.78 queued and zero held. On updates one and two, queued amounts were below 0.000001 and held amounts were zero. There were no deferred gate offers or metering residuals. Service excess stayed below 1e-10 across both sizes. All measures describe statistical estimates.

The mean fell from 50.8 to 40.2 minutes between the two new updates and the share below 90 rose from 88.68% to 98.38%. In the second update there were still about 52,103 hires at or above 90 minutes. Of the 175,508 unresolved workers, the cleared tiers recorded about 175,124 pay trims and 384 pending after road refills. The two totals account for the final residual to rounding on this input. Another 168,776 workers whose best offer paid too little are already included in unmatched. The next hiring question is whether applicants can bid within the pay range they would actually accept, while preserving one willingness distribution per skill across offers.

## Performance and reproduction

[SpillbackStudy](../../../src/Model/SpillbackStudy.cs) now indexes outgoing movements by road and demand class in their original order. This avoids scanning unrelated movements during repeated supply sweeps. The iteration cap, exact path cleanup, joint storage checks and tolerances are unchanged.

| Cumulative metropolitan time | GP-142 | 10G/H | Repeat |
| --- | ---: | ---: | ---: |
| Opening price | 77.9–84.6 s | 35.9 s | 39.0 s |
| First update | 124.7–132.1 s | 69.3 s | 61.6 s |
| Second update | 135.8–141.8 s | 92.9 s | 82.3 s |

The second update alone took 20.7–23.6 seconds, including 9.2–11.3 seconds in the forward supply sweeps. The new estimate supports substantially more traffic than the prior second update and takes longer for that individual update. The timings cover the combined changes and cannot isolate the effect of indexing. The next performance investigation should target repeated supply work on a fixed assignment and recheck all balances and final commute costs.

Release .NET, single-threaded solves, two-year turns, ten-minute bins. Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The [1.1 parameter digest and demographic schedule hash](labour.md#measurement-and-reproduction) are unchanged. SHA-256 opening hashes match the [GP-133 cities](decision-stability.md#measurement-and-reproduction) and local GP-142 inputs. No player saves were used.

Each metropolitan timing starts at snapshot creation and excludes report writing and cancellation. The two runs agreed on the three assignments, crossing estimates, queues, unmet visits and monitored outcomes. Calling-thread allocations were about 2,816, 1,805 and 555 MB by stage. Peak process working set was 2.32 GB. The district decision runs took 14.6 seconds connected and 6.0 seconds divided from snapshot through in-memory commit after subtracting observation time. Allocations were 937 and 750 MB. The separate district profile reproduced all 60 feedback records apart from timing, both reviews and both development totals.

Run the three opt-in tests with separate, empty scratch directories for the decision and profile reports. Do not mix output from the two observers. The metropolitan test deliberately cancels after update two. Independent empirical accuracy and a complete metropolitan comparison remain unmeasured.

```powershell
$env:MEGABLOCK_BENCH='1'
$dotnet='C:/Program Files/dotnet/dotnet.exe'
$env:MEGABLOCK_RESULTS=Join-Path (Get-Location) ('.godot/profile-'+[guid]::NewGuid())
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~TurnProfileTests.District
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~TurnProfileTests.Metropolitan
$env:MEGABLOCK_RESULTS=Join-Path (Get-Location) ('.godot/decision-'+[guid]::NewGuid())
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.DistrictDecision
```
