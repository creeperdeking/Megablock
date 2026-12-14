# Phase 8D · Choosing a home and a job together

Open **City simulation → Travel & housing report → Housing choices at turn end**. The first lines count voluntary household moves from suitable homes. The next lines count workers. A household may have up to three earners and may change employers without moving. A worker who was unmatched can also propose a job.

**Previous choices matched** compares last turn's preferences with the current assignment by home, workplace, job requirement and sector. The count is the overlap in workers, capped at the requested amount for each combination. It cannot identify individuals or show how many would have got the same job anyway. **Next turn** also includes movers keeping a job and entrants with prospective work. A proposal adds no income, commute, shopping capacity or employment to the current turn.

## What changes a decision

[Housing prices and land value](home-choice.md) still use committed asks and the independent final travel estimate. The current time price for residential bids, moves and entry is **35% of hourly pay per commuting hour**, scaled by workplace attendance. The expected work trip still has to fit within 5,400 s for both directions together, including parking. The 40–75 minute review band has no effect on a bid.

For a fitted group, compare keeping its home and work, changing work at home and moving to another connected block with retained or new work. Compare each available dwelling size that meets the group's minimum. For each earner at each address, compare the representative job with the best available compatible vacancy by pay less expected travel time cost. An employed member must have feasible work at the new address. A job seeker can replace support with earnings if the offer covers the lost support and commuting expense. Other income stays with the group.

[Shared living](housing.md) adds two constraints. Roommates must each afford half the rent after their own expenses and changes of earnings. An extended family pools income. When it includes a retiree the new home must also meet the shopping limit of 1,800 seconds round trip. Transfer the retiree in the 65+ age group with the other movers.

Use daily medium-wage units for all terms. A two-earner household pays the time cost of each earner's own trip. A 30 minute increase for one full-attendance worker costs 2.1875% of that worker's daily pay. This is a preference cost. Only cash expenses enter affordability.

```text
cash left = household income after job changes − local essential goods − commuting expenses
limit = min(cash left, housing share × (permanent income + 0.4 × change in earnings and support))
travel = 0.35 × attendance × sum(daily pay × round trip seconds) / 28,800
value = cash left − asking rent + local shop value
        + space weight × limit × ln(usable m² / 65)
        − travel − moving expense
```

- Require rent at or below the prospective limit. The income adjustment uses the same smoothing rate as the census. The space weight is provisionally 1.0 for multi-person households needing family housing and 0.8 otherwise. This gives those families 25% more weight on extra space at the same spending limit.
- A move costs **one month of the destination rent**, spread over 24 months. Deduct one twenty-fourth of the daily ask from the comparison. A job change at the same address costs no rent surcharge. This rule also applies to the offers for incoming residents. The separate [retirement rule](development.md) is unchanged.
- For voluntary moves, positive gains attract a fraction `gain / (gain + 0.15 × current limit)`. Keep the existing 10% limit on residents leaving a block for another address. An unmet group seeks a feasible fit before the voluntary pass. Local construction for unmet needs and retiree moves retain precedence.
- The reported change in travel time for movers compares the old and proposed trips of members who already worked. It averages across those workers within the household, then across households. A first job has no previous commute to compare.

## Bounded choices and next-turn priority

Extract one representative assignment per home and worker qualification, using the largest actual assignment after splitting each job tier among qualified workers. Use the group's estimated earnings. Keep up to eight vacancies per address and **job requirement**, ranked by net pay. Search these lists down to the lowest requirement the member can fill. Cache the best offer until its shared quantity runs out. Reuse the shortlist across household groups. There is no new all-city matrix per household.

All addresses draw on the same parking-adjusted vacancy count per workplace, requirement and office or ordinary sector. Split a group if a dwelling or job runs out, including when several earners want the same position. Allow at most eight awards per group. Existing residents claim vacancies before entrants. Changing jobs cannot start a chain of replacements within the same turn. Transfer the movers' worker qualifications and the origin's proportional under-65 age mix. Statistical ages and skills are separate, and the next census still caps participation at working age.

On commit, store one turn of preferences on the receiving home using stable workplace IDs. Preview leaves the opening state intact. Reload and rewind restore the recorded choices. Earlier saves without preferences work normally. Non-developing experiments ignore priority.

The next hiring pass visits higher job requirements first. Within a tier, give compatible preferences first access to available workers and positions. Check the current sector, travel eligibility and parking. Shared network methods still require service grants. Fractional hiring seeds the initial assignment with these choices and can reduce quantities after congestion feedback. An expired or unsuccessful preference creates no entitlement in later turns. Final independent pricing can expose trips over budget and remains visible in the report.

The search is a deterministic approximation. Earlier origins can exhaust offers, shortlists can miss alternatives, and the best individual net pay need not produce the best possible joint household budget. Arrivals retain the existing nearest-employer shortlist and average sector premium. New construction supported by unmatched local workers remains a demand signal. There are no individual contracts or known leases.

## GP-088 verification

`JointChoiceTests` opens three positions near a home that is too far from the original job. Three qualified workers can then move, and the positions cannot also attract entrants. Other fixtures cover previously unmatched workers, job changes without a move, unavailable parking, qualification and sector changes, removal of an employer, competition for fewer openings, a 5,400 s round trip and a 5,400.01 s rejection. `TurnHistoryTests.LandHistory` checks preview, commit, save, reload, archived results and rewind.

Local Release tests on a working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The timing window includes snapshot capture, calculation, final review, development and in-memory commit. It excludes file I/O and drawing. Allocations are cumulative on the test thread. Timings on a shared machine are indicative. The model uses 600 s intervals and estimates demand and delay without loading individual journeys. GP-027 empirical validation remains **NOT_MEASURED**.

### Uniform zoning

`HomeChoiceTests.UniformTurns` with Fractional + spillback + adaptive routes. City SHA-256 `1B8564CAB70832D73ED85BF1239800756FC8617C49AF9A2B80EE32B19BFDDBC2`. One sequence per model in the paired comparison. The 8C control used the earlier housing-only source with the same 35% time price, templates and road geometry as 8D. IntersectionLayout Git blob `436ef75fcb3dfe4cc162279a42a94bd72b0d2bf5`. Each sequence evolves independently. Only the opening employment and commute calculation is common to both.

| Closing year | Model | Mean min | Hires below 90 min | Filled | Unmatched | Vacancies | Arrivals | Voluntary moves | Longer trip |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 8C | 33.71 | 99.16% | 312,732 | 62,370 | 112,533 | 37,801 | 9,291 | 4,342 |
| 2008 | 8D | 33.71 | 99.16% | 312,732 | 62,370 | 112,533 | 20,704 | 10,035 | 5,919 |
| 2010 | 8C | 37.10 | 96.33% | 328,619 | 66,782 | 96,646 | 28,317 | 8,127 | 2,369 |
| 2010 | 8D | 40.61 | 94.74% | 340,175 | 47,467 | 85,089 | 16,030 | 8,843 | 3,951 |
| 2012 | 8C | 40.48 | 97.20% | 346,662 | 63,446 | 78,602 | 21,447 | 10,489 | 1,716 |
| 2012 | 8D | 38.10 | 95.89% | 344,606 | 52,151 | 80,659 | 2,027 | 8,626 | 5,619 |

| 8D year | Proposed job changes | With a move | Previously unmatched | Prior choices matched | Next priority | Seconds | MB allocated |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 79,641 | 25,460 | 18,590 | No prior choices | 102,335 | 18.00 | 371 |
| 2010 | 46,774 | 14,666 | 10,581 | 51,693 of 102,335 | 66,265 | 15.11 | 356 |
| 2012 | 48,686 | 18,397 | 10,602 | 32,152 of 66,265 | 65,049 | 12.21 | 361 |

All six assignments remained unsettled. All met the 90% review threshold for filled jobs strictly below 90 minutes. Only one 8D mean reached the 40–75 minute review band. Prioritising residents reduced the number of openings supporting arrivals. The lower unmatched count in 2012 coincided with fewer filled positions and fewer residents arriving. These results do not establish an equilibrium or a sustained employment gain.

Each final review had zero held or deferred demand, under 0.000002 vehicle equivalents pending and under 0.000001 unmet shopping visits. The 8C sequence took 18.35, 16.91 and 36.98 s and allocated 329, 325 and 325 MB. Treat runtime comparisons cautiously because of concurrent machine load.

A final 8D repeat after tightening fractional transfer checks took 15.81, 22.92 and 22.46 s. The three saved benchmark rows were identical to the 8D results above after excluding timings and allocation counters. The city file's SHA-256 stayed unchanged.

### Metropolis

`HouseholdTests.VitalMetropolis` starts with 2,000 blocks, 10 million people and 5 million active positions. The method is queued capacity on fixed routes, with five feedback rounds. It does not simulate spillback. Input SHA-256 `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6`, dwelling mix SHA-256 `73C53A20768054533B8CA839C09C68CA19965856E39E655E65915484D9088E4E`.

Two single-turn runs, one before and one after caching each address's best remaining offer, produced identical final review and housing figures. Elapsed times were 115.72 and 164.39 s, both within the 180 s review target. Development after pricing took 21.32 and 28.72 s. Each allocated 9.07 GB, with peak process working sets of 1.61 and 1.78 GB. The latter run overlapped part of a separate UI check. These timings do not demonstrate a speedup or measure metropolitan performance of fractional spillback.

- 587,638 workers proposed different work, including 295,650 moving to another block. Next-turn priority covered 1,080,148 workers including arrivals and retained work. 252,304 of 548,523 voluntary household moves involved a longer commute.
- The assignment was **unsettled**. Mean daily travel to work and back was 27.61 minutes, below the review band. 99.92% of 3,784,930 filled positions were below 90 minutes. Independent pricing put 3,047 above it. There were 1,157,924 unmatched workers and 1,215,070 vacant positions.
- No pending vehicle equivalents or end-of-day reservation backlog remained. Estimated demand deferred at gates was 30,110 vehicle equivalents. Metering residual was 7.34, with six spillback risks. Spatially held demand was unmeasured. Estimated unmet shopping was below 0.000001 visits. No actual journeys were credited.
