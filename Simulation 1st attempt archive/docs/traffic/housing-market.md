# GP-106 and GP-107 · Why newcomers found no homes

**Residents took the available homes near open jobs before newcomers could apply.** This ordering, combined with the commute limit, explains zero immigration on Uniform zoning. The large vacancy number at the end of the turn includes homes released too late to be offered. This is a consequence of the model's timing. It does not show that the real city would have no migration.

## Checking the original city

The [eight-turn replay](../../tests/SharingStudy.cs) reproduced the [GP-105](sharing-years.md) responsive per-block housing data. All 329 blocks with rent quotes had family dwellings only. In 2022 the baseline had 5,088 remaining positions plus 1,726 possible new positions after resident claims. The entry step offered 48 built vacancies plus room for 193 more homes. None had a feasible commute to those positions. We looked across the entire remaining job pool before applying the eight-employer shortlist or the rent test. This held in every baseline turn.

At the close, 13,444 of 15,758 vacant homes could reach an opening, and 12,247 could also reach staffed shops within 30 minutes. Holding the entry-stage positions and travel estimates fixed, all 13,444 had at least one shortlisted wage supporting the rent. These are potential connections. A single vacancy can be accessible from many blocks and allocation would exhaust it. The game also re-estimates household demand after movements, deaths, exits and regrouping, so differences between snapshots cannot all be attributed to individual moves.

## Where the opportunities go

The 9D.6 run below uses the same remaining job set for every column in one row. The first column counts built vacancies after local housing bids and before moves between blocks. The entry step considers remaining vacancies plus the permitted construction tranche. In all eight turns, every offer left at entry exceeded the daily commute limit for all reachable open positions. There were no missing-cost, disconnected-only or parking-only exclusions at that stage.

| Year | Near jobs before moves | Built vacancies at entry | All entry offers | Offers near jobs | Vacant at close | Near jobs and shops at close | Homes split |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 1,188 | 898 | 3,506 | 0 | 3,565 | 602 | 0 |
| 2010 | 723 | 569 | 3,205 | 0 | 4,442 | 1,761 | 3 |
| 2012 | 982 | 382 | 1,872 | 0 | 13,601 | 10,528 | 3 |
| 2014 | 7,169 | 163 | 818 | 0 | 17,052 | 13,342 | 24 |
| 2016 | 8,609 | 538 | 1,729 | 0 | 19,884 | 16,154 | 11 |
| 2018 | 9,881 | 496 | 835 | 0 | 20,503 | 15,699 | 24 |
| 2020 | 11,034 | 351 | 815 | 0 | 21,939 | 16,895 | 50 |
| 2022 | 13,085 | 336 | 802 | 0 | 23,562 | 18,767 | 57 |

The [timing control](../../tests/MigrationTests.cs) holds work access and ten vacancies fixed. On the turn all retirees leave a full block, zero entrants can use their homes. Next turn ten workers and their households enter, adding 20 people. Removing the jobs stops entry. Varying shopping between 1,800 and 1,801 seconds leaves entry unchanged. The retail budget applies to retirees. For entrants, basket prices affect disposable income and shopping access affects preferences. The [boundary control](../../tests/GrowthTests.cs) admits workers with a 5,400-second daily trip and excludes them at 5,401 seconds.

## Rent smoothing and smaller rentals

The three cases use the same age and rent-responsive household formation, with one additional change at each step. [9D.5](housing.md) smooths the comparable weight near full occupancy and changes the committed step from 50% to 35%. 9D.6 also permits two smaller rentals in a persistently vacant family home when local demand supports both. No case changes entry priorities, retiree income, shopping limits or the four-year grace period.

| Measure | 9D.4 | 9D.5 | 9D.6 |
| --- | ---: | ---: | ---: |
| Blocks with repeated swings above 2% | 114 | 62 | 62 |
| Above 5% | 93 | 21 | 23 |
| Above 10% | 68 | 0 | 0 |
| Mean absolute block rent change (%) | 10.21 | 6.50 | 6.59 |
| 2022 mean rent index | 34.42 | 35.99 | 35.86 |
| 2022 priced out before competition (%) | 46.5 | 48.7 | 48.6 |
| 2022 vacant dwellings | 15,758 | 23,196 | 23,562 |
| Mean local shortage per turn | 3,601 | 4,403 | 4,390 |
| 2022 local shortage | 336 | 174 | 142 |
| Gross new construction | 11,447 | 11,042 | 11,386 |
| Gross family homes split | 0.0 | 0.0 | 172.2 |
| Homes removed | 305 | 375 | 318 |
| Retirees leaving in 16 years | 140,900 | 154,575 | 154,395 |
| Of those, living near shops | 121,927 | 138,670 | 137,125 |
| 2022 residents | 731,698 | 718,026 | 718,190 |
| 2022 people per occupied dwelling | 2.42 | 2.44 | 2.43 |
| 2022 mean round trip (min) | 44.6 | 42.2 | 41.3 |
| 2022 hired under 90 minutes (%) | 94.56 | 97.92 | 98.01 |
| 2022 hires repriced above 90 minutes | 17,352 | 6,621 | 6,329 |
| Snapshot through commit (s per turn) | 140.9 | 147.5 | 136.3 |
| Calling-thread allocations (GB over 8 turns) | 10.20 | 10.16 | 10.13 |

A repeated swing means four consecutive changes alternating in sign and each strictly above the stated magnitude. We use 329 complete block series, with one vote per block. The mean absolute change covers all seven transitions on each block. The 2% rule and target of fewer than 114 flagged blocks were set before the comparison. The other thresholds describe sensitivity. The city rent index uses unit weights before development with a medium daily wage of 100. Shortage sums local deficits after development.

Smoothing reduced repeated reversals. It also kept the weight on comparable rents higher for moderately vacant blocks, and rents and retiree departures rose. At least 88.8% of retirement exits in the combined run came from homes with shopping already within budget. Those households faced a housing problem. The remainder can have both problems. No broad pension adjustment was made.

Across sixteen years, 172.2 family homes were converted. Each split creates two rentals for one original home. Only 344.4 smaller rentals remained at the end, compared with 23,562 vacant dwellings. In 2022 none of the 18,767 closing vacancies near shops had an ask at or below 0.174 medium wages, the maximum solo retiree budget under this schedule. The benchmark uses an optimistic ceiling. A given retiree may have less, while a multigenerational family pools income. The overlap between persistent vacancies and affordable local demand is small. A working hypothesis for a next experiment is to offer a bounded second pass over newly released homes using remaining jobs and one shared housing ledger. This would test the timing explanation without giving outsiders priority or relaxing travel limits.

## Evidence and limits

[Run instructions](validation/README.md) · [Results by turn](validation/housing-market.json) · [Validation contracts](validation/scenarios.json)

One .NET 8 Release trajectory per case, each from the same 367-block 2006 save, SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The opening hash was checked again after every in-memory commit. The tree was based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Each case ran independently with retained history. The runs overlapped with builds and one another. Elapsed times include snapshot creation, solving, development and commit. They exclude loading, the diagnostic scan and file output. Peak process working set reached 445 MB. The times describe the loaded machine and cannot establish a relative speed difference.

Every fractional adaptive spillback estimate was unsettled at the 30-round cap. The planner used 144 ten-minute service bins and 19 metering periods. Estimated pending volume stayed below 1.74e-06, unmet shopping below 0.0038 visits and service excess below 2.3e-13. Held, deferred and residual offers were zero. There was no physical loading or measurement of stranded vehicles. Over-budget hires on repricing are reported separately from the inclusive daily entry budget. The small differences between 9D.5 and 9D.6 include subsequent changes in hiring and congestion. These are statistical model outcomes. GP-027 remains NOT_MEASURED.
