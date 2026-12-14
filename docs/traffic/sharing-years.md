# GP-105 · Does rent-responsive sharing stabilize housing?

**Sharing reduced the mean local shortage by 41.3% while more blocks experienced repeated rent swings.** The responsive city retained 9,086 more residents by 2022. Both simulations had zero outside arrivals and all departures were retirees. The smaller quantity gap coexisted with affordability problems.

The [paired study](../../tests/SharingStudy.cs) ran from the 2006 Uniform zoning save through 2022. Both cases used the same zoning, job market, price setting, migration and demographic rules. In the control, sharing changed only with the age mix. In 9D.4, prior asks and individual budgets also changed the sharing rates. The control applies both to the solver's economic observations and the final census. Each trajectory had its own in-memory history.

## Eight two-year turns

In the table, R means rent-responsive and A means age-only. Asking rent is a weighted mean over quoted dwellings before development. A medium daily wage is 100. Shortage sums the positive gaps between housing groups and local units after development. Vacancies elsewhere cannot erase local shortages. All counts are fractional estimates rounded for display.

| Year | Rent R | Rent A | Short R | Short A | Vacant R | Vacant A | Built R | Built A |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 30.75 | 30.65 | 19,379 | 21,250 | 3,944 | 3,552 | 1,966 | 1,855 |
| 2010 | 34.90 | 34.85 | 3,908 | 6,026 | 12,157 | 9,614 | 2,213 | 2,435 |
| 2012 | 34.88 | 35.41 | 1,371 | 4,123 | 14,231 | 10,453 | 2,565 | 2,637 |
| 2014 | 34.62 | 35.66 | 1,375 | 3,993 | 13,093 | 10,163 | 1,481 | 2,105 |
| 2016 | 34.86 | 35.70 | 1,092 | 3,786 | 13,538 | 11,071 | 1,054 | 1,554 |
| 2018 | 35.03 | 35.46 | 811 | 3,774 | 13,591 | 10,747 | 551 | 701 |
| 2020 | 35.04 | 35.27 | 534 | 3,396 | 14,446 | 10,922 | 825 | 777 |
| 2022 | 34.42 | 34.79 | 336 | 2,711 | 15,758 | 11,959 | 792 | 189 |

Mean local shortage was 3,601 versus 6,132 homes per turn, a reduction of 41.3%. Gross construction totalled 11,447 versus 12,252 units and demolitions totalled 305 versus 271. The final responsive census estimated 12,329 fewer homes needed than the age-only schedule on its own closing population. This differs from the 7,014 gap in actual demand between trajectories because population and its distribution also changed.

## Local stability

The [predeclared check](validation/scenarios.json) flags at least four consecutive rent changes alternating in sign, each exceeding 2% of the preceding ask. Neither citywide mean triggered it, including with block weights fixed at 2008 quoted units. The same 329 blocks had quotes in every turn. They offered only family dwellings.

| Threshold | Responsive blocks | Age-only blocks |
| --- | ---: | ---: |
| 1% | 124 | 68 |
| **2%** | **114** | **59** |
| 5% | 93 | 46 |
| 10% | 68 | 27 |

At 2%, 43 blocks triggered in both runs, 71 only with price feedback and 16 only in the control. This check is a warning about repeated swings. A short sequence cannot establish a permanent cycle. Other thresholds are sensitivity checks.

Block 48 at grid position (22784, 30208) illustrates the local pattern. It was selected after observing the responsive run. Its supply stayed near 971 homes. Each price precedes that turn's moves.

| Asking rent | 2008 | 2010 | 2012 | 2014 | 2016 | 2018 | 2020 | 2022 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Responsive | 33.2 | 38.5 | 32.5 | 38.1 | 30.6 | 36.6 | 30.0 | 35.2 |
| Age only | 33.1 | 38.2 | 34.2 | 34.7 | 36.3 | 38.5 | 39.4 | 31.0 |

A mechanism to test next is how quickly [comparable rents](../../src/Model/ResidentialValue.cs) lose weight near full occupancy. Their weight falls from 65% at demand equal to supply to 16.25% at demand equal to 90% of supply. That can amplify a one-turn change in demand. The paired run does not isolate this mechanism from moves or unsettled hiring.

## Who remains in the city?

| Measure | Responsive | Age only |
| --- | ---: | ---: |
| 2022 population | 731,698 | 722,612 |
| Births less deaths, 16 years | 98,106 | 100,297 |
| Departures, 16 years | 140,900 | 152,176 |
| Outside arrivals, 16 years | 0 | 0 |
| 2022 people per occupied home | 2.42 | 2.35 |
| 2022 groups priced out before competition | 46.5% | 49.9% |
| 2022 retirees still waiting | 19,024 | 19,593 |

Both runs lost many retirees in 2010. The independent retiree income schedule tops out at 0.58 medium wages, including capital income. At 30% for housing, even the most generous solo limit is 17.4 points, or 34.8 for a couple. In 2022 the responsive run had 0.00% of quoted units within the solo ceiling and 44.69% within the couple ceiling, before vacancy and shopping checks. Family support can change affordability. Departures combine housing and shopping failures, so the exact cause of each exit is unavailable.

## Verification and limits

The first attempt exposed an invalid age distribution in 2010. Independent retirement exits had been capped before later family relocations reduced the eligible population. The corrected calculation caps departures after both passes and keeps excess claims waiting. Both cases were run anew with that fix. The [regression](../../tests/MigrationTests.cs) tracks a family move, newly retired people and prior waits together. The 2008 population, household totals and travel estimates reproduce the earlier one-turn reports. The corrected carryover of waiting retirees changes subsequent turns.

One run per policy, .NET 8 Release, working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Both sides verified SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C` on the 367-block city file at opening and after every turn. The first turn began from the save. Later turns retained the preceding committed expectations. No saves were written. See the [run instructions](validation/README.md) and [comparison data](validation/sharing-years.json).

Time from snapshot through in-memory commit summed to 372.3 s and 331.0 s respectively. Calling-thread allocations were 10.20 and 10.11 GB cumulative. Loading, analysis and file output were excluded. Background build load varied. These are execution observations, with no speed comparison intended.

All 16 fractional adaptive spillback estimates reached 30 rounds without settling. Each used 144 ten-minute service bins and 19 metering periods. Estimated pending volume stayed below 0.000002 and unmet shopping below 0.000000001 visits. Held demand, deferred offers and residual offers were zero. Maximum analytical service excess was below 2e-13. The final responsive commute was 44.6 minutes per working day with 94.56% of filled jobs strictly below 90 minutes. About 17,352 hires were above budget on independent repricing. The shared process peak working set reached 477 MB. No physical journeys, stranded vehicles or empirical accuracy were measured. GP-027 remains NOT_MEASURED.
