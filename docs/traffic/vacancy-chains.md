# GP-108 and GP-109 · Same-turn vacancy chains

**43,822 people entered Uniform zoning over sixteen years.** The [9D.6 comparison](housing-market.md) had zero arrivals. Each turn still had zero admissions through the original pass. All entrants came through one additional offer of homes released by local movers and retirees leaving the city.

The [development rules](development.md) protect existing residents, earlier grants and the city's worker intake limit. The calculation projects demand by dwelling size on each affected block before offering homes. Each incoming household must be able to pay the rent and find work within the 5,400-second daily commute budget, including parking. The extra pass uses no additional construction and generates no further local moves.

## Where the newcomers went

| Ending year | Homes released | Taken | Arrivals | Incoming workers | Departures | Net migration | Residents | Difference vs 9D.6 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 2,316 | 778 | 1,813 | 816 | 7,420 | -5,607 | 779,803 | 1,813 |
| 2010 | 3,839 | 1,809 | 4,185 | 1,883 | 23,725 | -19,540 | 771,106 | 5,943 |
| 2012 | 11,422 | 3,609 | 8,285 | 3,728 | 34,931 | -26,646 | 756,130 | 13,297 |
| 2014 | 11,383 | 4,508 | 10,277 | 4,625 | 19,464 | -9,187 | 760,718 | 22,075 |
| 2016 | 11,939 | 2,733 | 6,185 | 2,783 | 23,153 | -16,968 | 758,046 | 25,392 |
| 2018 | 11,943 | 1,440 | 3,235 | 1,456 | 19,994 | -16,759 | 755,370 | 25,021 |
| 2020 | 14,020 | 2,354 | 5,247 | 2,361 | 21,355 | -16,108 | 752,728 | 27,508 |
| 2022 | 14,907 | 2,074 | 4,596 | 2,068 | 20,454 | -15,858 | 748,426 | 30,236 |

Newcomers took 19,306 of 81,768 offers (23.6%) across 203 blocks. A home can appear in more than one turn. Counts are fractional estimates rounded for display. The worker share was 45%. Existing vacancies supported 19,472 incoming workers and planned positions supported 248. These are capacity claims and preferences carried to the following turn. Actual assignment is checked again. The experiment does not track the eventual employment of individual entrants.

| Ending year | Open positions at entry | Potential new positions | Open positions claimed | New positions claimed | Unmatched residents before development | Active positions before development |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 62,726 | 0 | 816 | 0 | 34,247 | 425,265 |
| 2010 | 55,863 | 0 | 1,883 | 0 | 30,664 | 428,210 |
| 2012 | 4,862 | 0 | 3,728 | 0 | 36,809 | 357,754 |
| 2014 | 7,774 | 0 | 4,625 | 0 | 40,999 | 358,779 |
| 2016 | 3,410 | 0 | 2,783 | 0 | 44,368 | 351,458 |
| 2018 | 1,207 | 939 | 1,207 | 248 | 40,764 | 350,140 |
| 2020 | 4,029 | 0 | 2,361 | 0 | 47,353 | 348,080 |
| 2022 | 2,511 | 0 | 2,068 | 0 | 46,635 | 343,398 |

The job counts in the first two columns are the remaining offers after local claims. The next two columns show positions claimed in the additional pass. Existing residents can remain unmatched while newcomers are admitted elsewhere. Commutes, qualification requirements and housing costs restrict which positions can be taken. The study does not isolate those effects individually.

The 2008 estimate matches the prior run on mean commute, rent and departures before entry. The first-pass offer set contained no homes within reach of work. Releasing homes admitted 1,813 residents on that same employment and travel estimate. Later turns include feedback from earlier migration.

## Population and housing

The starting population was 774,492. Births less deaths added 100,608 residents. Net migration was -126,673, including 170,496 departures, all retirees. Relative to the prior trajectory, arrivals added 43,822, departures changed by +16,101 and natural growth changed by +2,514. The final population difference was +30,236.

| 2022 | 9D.6 | 9D.7 |
| --- | ---: | ---: |
| Residents | 718,190 | 748,426 |
| Vacant homes | 23,562 | 12,986 |
| Local shortage | 142 | 672 |
| Mean asking rent index | 35.86 | 38.87 |
| Priced out before competition (%) | 48.6 | 48.9 |
| Residents per occupied dwelling | 2.43 | 2.45 |
| Retirees waiting | 19,987 | 24,898 |
| Mean work round trip (min) | 41.3 | 43.4 |
| Hires strictly below 90 min (%) | 98.01 | 98.08 |
| Hires above budget on repricing | 6,329 | 6,490 |

Vacancies and local shortages are measured after development. Both can occur together. Asking rent is quoted before development, weighted by dwellings, with a medium daily wage of 100. The retiree rules, rent adjustment, sharing, subdivision and business policies are unchanged. The 2020 mean commute of 39.7 minutes fell just below the review band. The 2022 household size also falls below its reference range. The results describe one map and one trajectory per policy. The 2.5–3.5 household size and 40–75 minute mean round trip checks are diagnostic.

## Reproduction and checks

The [opt-in study](../../tests/SharingStudy.cs) used .NET 8 Release based on `4150727a616507e2aa589a9a9d965ed0281681e5`. It began with the same 367-block 2006 city as GP-106, SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The opening save hash was checked after each in-memory commit. The comparison uses the archived [9D.6 split series](validation/housing-market.json). See [instructions](validation/README.md), [results](validation/vacancy-chains.json) and [validation contracts](validation/scenarios.json).

The [timing control](../../tests/MigrationTests.cs) admits ten workers and their households on the release turn instead of delaying them until the next turn. It also checks local movement, continuing shortage, price, job and intake caps, the inclusive commute boundary and planned openings. [Turn history](../../tests/TurnHistoryTests.cs) checks reload, previous turn and deterministic replay. The full run checked population, labour and dwelling accounting, closed census demand at destinations, earlier claims and the shared worker limit. During the run a numerical guard was added to skip a redundant household conversion on completely emptied blocks with default sharing. No block with a release in this trajectory had zero provisional residents.

All eight fractional adaptive spillback estimates remained unsettled after 30 rounds. There were 144 ten-minute service bins and 19 metering periods per turn, except in 2012 and 2014 which used 20. Maximum pending estimate was 1.881e-06, maximum unmet shopping was 8.833e-13 visits and maximum analytical service excess was 1.705e-13. Held, deferred and residual offers were zero. There was no physical loading or measurement of stranded traffic. Empirical accuracy remains NOT_MEASURED under GP-027.

Snapshot through in-memory commit took 836.7 seconds total, averaging 104.6 seconds per turn, range 69.5–120.3 seconds. The whole development stage averaged 1.71 seconds, including the second pass. Calling-thread allocations totalled 10.15 GB. Peak process working set reached 422 MB. Loading, analysis and file output were excluded. Background build activity varied. No relative speedup is inferred.
