# Do workers get offers they would accept?

[Simulation handbook](../README.md) · [Previous corridor study](corridors.md) · [Scenario contracts](../../traffic/validation/scenarios.json)

## The change in hiring (10J)

Consider 100 workers who would all take a nearby job. Only 65 would make a 90-minute round trip at the same pay. With 40 nearby vacancies and 2,000 distant vacancies, their best offer used to let all 100 compete for both sets of positions. Some won distant jobs and then rejected them. Now 65 take distant jobs and 35 take nearby jobs in the analytical test. Splitting the distant employer in two still gives the two employers a combined pool of 65 applicants.

[ReservationWages](../../../src/Model/ReservationWages.cs) computes how many remaining workers of each compatible skill would accept each offer. It retains the local wage reference, 85–100% reservation range, 35% value of time, attendance adjustment and inclusive 5,400-second daily limit. [PayBids](../../../src/Model/PayBids.cs) enforces the resulting limits before employers divide positions among applicants.

For each home and job tier, sort offers from the smallest willing pool to the largest. At each offer the total applications to it and all worse offers must fit its pool. Earlier bookings consume some of that room. A better offer already booked can also tighten the limit on a lower one. A backwards scan checks that every larger pool has room. The allocator preserves the existing gravity weights within each group of offers, merging adjacent groups when the worse group would otherwise get more bids per unit of weight. Excess applications go to acceptable alternatives. Employers debit only their accepted share.

Saved priorities, retained contracts, single exchanges and corridor retries draw on the same ledger. A road cut returns willingness for reuse. The independent payroll calculation still sorts accepted offers by net pay and checks individual skill pools. Workers who would take a better job can lose it to another applicant. They count as unmatched when no acceptable vacancy remains. Gross bids, rejected offers and final unplaced workers measure different things. No pay decision establishes a departure.

## What changed in spillback (10I)

[SpillbackStudy](../../../src/Model/SpillbackStudy.cs) stores one authoritative grant for each movement, grouped by source road and demand class. A forward supply check reads a contiguous range of grants. Every road begins each bin with all four classes due for inspection. After a cut, the receiving road marks the affected class for another check. When a road is revisited, the other classes can skip a check if their inflows and discharges have not changed. The scheduling order, local exit tolerance, joint storage calculation, sweep limit and exact path cleanup are preserved.

GP-147 uses a loop with different circulating volumes in each class. A test observer evaluates every skipped inequality and verifies balances by class. GP-134 and GP-138 still exercise exact reconciliation at the sweep cap. The first implementation combined the exit and downstream checks without repeating the original exit tolerance. This caused tiny differences at district update 13. Restoring the tolerance removed the discrepancy.

## The same 2,000 blocks and ten million residents

The previous rows are recorded GP-145 observations. Each new metropolitan probe stopped after two feedback updates. No development or commit took place. Quantities are rounded statistical estimates. The seed has no independent commute histogram.

| Estimate | Hired | Hired below 90 min | Unmatched | Unresolved | Unserved visits |
| --- | ---: | ---: | ---: | ---: | ---: |
| Previous seed | 3,251,878 | — | 1,311,418 | 379,558 | 1,142,253 |
| New seed | 3,258,498 | — | 1,312,992 | 371,364 | 1,168,771 |
| Previous update 1 | 3,226,283 | 2,860,989 | 1,537,094 | 179,477 | 661,459 |
| New update 1 | 3,284,866 | 2,904,280 | 1,654,281 | 3,706 | 639,189 |
| Previous update 2 | 3,222,641 | 3,170,537 | 1,544,705 | 175,508 | 594,324 |
| New update 2 | 3,282,922 | 3,232,051 | 1,658,323 | 1,610 | 563,707 |

At update two, about 60,281 more people had work and 113,618 more were classified as unmatched. These are aggregate differences across identical populations. The latter include about 182,553 workers in total whose best feasible offer paid too little. No departure follows from losing a bid. The cleared payroll audit trimmed less than 0.000001 worker at each checkpoint. Almost all 1,610 remaining unresolved applicants were in the medium-requirement job tier after corridor refills. The opening still has substantial unresolved demand and more unmet shopping than before.

The mean daily commute went from 50.7 minutes at update one to 39.4 at update two, just below the 40–75 minute review band. The share strictly below 90 minutes went from 88.41% to 98.45%. The crossing reached the same planned 10,446 west-to-east hires on all three observations. These observations cannot establish metropolitan settlement or a three-minute turn.

## What the bridge does in the 200-block cities

Both district estimates reached the 30-update limit. The connected arm gained 9,617 jobs below 90 minutes over the divided arm and eliminated about 19,304 unserved shopping visits. The final economic window was stable on the connected arm, but its independent commute review still failed. The divided arm had an unstable economic window.

| Final estimate | Hired | Below 90 min | West residents below 90 min | Unresolved | Over 90 min | Mean daily minutes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Previous connected | 356,195 | 353,812 | 107,216 | 473 | 2,383 | 25.5 |
| New divided | 346,067 | 346,067 | 100,000 | < 0.01 | 0 | 25.5 |
| New connected | 356,690 | 355,684 | 109,010 | < 0.01 | 1,006 | 24.2 |

The 1,006 over-budget estimates were west-to-east. They averaged 2.56 minutes over, including 894 workers within five minutes of the limit. The connected arm's mean absolute pricing error was 51 seconds, above the 30-second limit. Both district means remain below the review band.

## Runtime and evidence

| Metropolitan stage | Pay-aware before optimization | Final | Forward supply before | Forward supply final |
| --- | ---: | ---: | ---: | ---: |
| Opening | 48.4 s | 38.2 s | 12.4 s | 5.6 s |
| Update 1 | 29.4 s | 24.1 s | 8.4 s | 4.4 s |
| Update 2 | 22.0 s | 17.7 s | 9.4 s | 5.1 s |
| Total | 99.8 s | 80.0 s | 30.1 s | 15.1 s |

One local profile per stage of implementation. The final build also caches pay limits for repeated vacancy checks. Timings include compilation by the runtime and system variation. The earlier 10G/H probe took 82–93 seconds, so the net gain over that version is less certain. On the smaller maps, combined forward supply time varied from 4.6 to 5.3 seconds across the two profiles. The 10I optimization is most promising on large networks. At the final metropolitan checkpoint, forward supply took 5.1 seconds, route costs 1.9 seconds and shopping road admission 1.8 seconds. The opening's two corridor refills together took about 9.9 seconds.

The pay-aware profiles before and after the optimization agreed exactly on recorded non-timing outcomes, bids, tier results, crossing demand, queues and sweep counters in all 65 observations including the seeds. District feedback records excluding elapsed time, both independent reviews and both development totals also matched a separate decision run. Maximum reported service excess was below 1e-10. No deferred gate offers or metering residual at the metropolitan checkpoints. Midnight queues were below 0.000001 vehicles, with zero held. These are estimated volumes. Empirical accuracy remains unmeasured.

Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Simulation version 1.3.0 keeps the [parameter and demographic hashes](labour.md#measurement-and-reproduction) and changes the warm-start key. All three SHA-256 opening hashes matched the [10G/H inputs](corridors.md#performance-and-reproduction). Use the same three opt-in commands there in new scratch directories. The pre-optimization comparison used the intermediate working tree and is local evidence. No alternate solver, cutoff override or player save was used.

Release .NET, one thread per solve, ten-minute bins and two-year planning turns. Profile timing runs from snapshot through the indicated observer excluding report writing and cancellation. Final metropolitan calling-thread allocations were 3,041, 1,922 and 656 MB in successive stages. Peak process working set was 2.21 GB. The decision runs from snapshot through in-memory commit took 13.4 seconds connected and 6.2 seconds divided after subtracting observation time. Allocations were 985 and 779 MB.
