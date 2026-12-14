# Controlled zoning interventions in Uniform zoning

**GP-098 · One run per case · 2006 to 2022 · 367 blocks**

These are the original results before the [retirement and profitability changes](calibration.md). The current benchmark uses the revised rules. Preserve this comparison when reviewing new runs.

Each case begins with the same residents, dwellings, active and built jobs, infrastructure, travel settings, demographic schedules and committed expectations. No changes were made to the live save. The interventions add permission to develop on occupied residential blocks. They preserve the homes, curb spaces and existing road geometry. Additional floor area and off-street parking follow the existing sector's design ratios and enter use with construction. This is a statistical overlay. It does not check the architectural feasibility of adding floors to individual buildings.

| Case | Intervention and hypothesis |
| --- | --- |
| A | Unchanged zoning provides the comparison. |
| B | Add five office sites next to existing offices. Expect more jobs filled and more arrivals. |
| C | Add the same office capacity far from existing offices. Measure take-up and access to work. |
| D | Add five small retail sites near underserved homes. Expect shorter shopping trips and fewer retiree departures. |
| E | Combine B and D. Check whether growth persists and whether local shopping mitigates retiree departures. |

Each office site permits 10,000 positions. Each retail site permits 2,000. The five sites in a group are at least three block widths apart. B and C respectively select residences closest to and farthest from the nearest active office block by straight-line distance. D selects the longest mean shopping round trips in A's opening assignment, excluding the chosen office sites. Ties follow placement order. The southern district in the local analysis is the 39 initially inhabited blocks at or beyond the northernmost new peripheral office site (map Y ≥ 37,888). This district comparison is exploratory.

## City outcomes

The population column uses the 2022 closing stock. Hiring and travel refer to the 2020–22 final assignment and independent review, before the last development decisions. Employment is the share of the modelled workforce assigned a job. Travel is in minutes, outward and return combined. Arrivals and departures sum the eight turns.

| Case | Population | Employed | Employment | Commute | Below 90 min | Shopping | Arrivals | Retiree exits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| A | 768,780 | 343,133 | 88.4% | 43.5 | 95.4% | 32.7 | 50,808 | 155,184 |
| B | 858,261 | 396,948 | 91.6% | 42.9 | 99.5% | 31.8 | 158,258 | 176,759 |
| C | 831,997 | 404,285 | 95.2% | 39.2 | 99.3% | 33.3 | 137,366 | 183,092 |
| D | 792,693 | 346,091 | 88.8% | 40.9 | 99.5% | 27.8 | 52,085 | 123,425 |
| E | 887,006 | 406,601 | 94.0% | 43.1 | 99.3% | 28.6 | 156,347 | 135,000 |

### Where employment grew

Both office interventions attracted substantial activity. By 2010 the central sites had 2,128 active positions compared with 20,000 at the peripheral sites. In the last assignment, the central sites employed 46,797 people and the peripheral ones employed 49,860. Both designs allowed 50,000 positions. The difference in citywide employment includes indirect changes to other offices and retail.

The local times below are means for employed residents using assignment costs. The independent citywide review reprices the assignment and may give different travel times. The shopping mean uses served visits. The 30-minute retirement rule uses the nearest accessible staffed shop at an affordable residence, so an area's mean shopping trip cannot establish individual eligibility.

| Case | South commute | Other commute | South shopping | South residents | South aged 65+ | Share aged 65+ |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| A | 68.9 | 39.3 | 71.9 | 82,359 | 2,442 | 3.0% |
| B | 67.3 | 42.4 | 71.8 | 72,357 | 2,238 | 3.1% |
| C | 32.4 | 39.6 | 70.9 | 107,026 | 3,263 | 3.0% |
| D | 52.7 | 40.0 | 36.7 | 96,883 | 46,643 | 48.1% |
| E | 53.4 | 42.5 | 39.0 | 97,051 | 48,705 | 50.2% |

C gives the southern district a second employment centre. Its employed residents increase from 29,980 to 52,653. Commutes elsewhere change by less than a minute. The citywide mean dips below the 40-minute review range in the last four turns. This local improvement provides a plausible explanation to investigate before adjusting commute preferences.

### Retail access and migration

D's new sites serve 20,000 daily visits in the last assignment. The city finishes with only 2,301 more active retail positions than A despite 10,000 positions on the new sites. The remainder is offset by changes elsewhere. All five sites were fully developed by 2016.

Retiree departures in D decline by 31,759 citywide. The 39 southern blocks record more departures, with 46,781 across the run compared with 10,963 in A. The local population exposed to this rule also increases sharply. By 2022, about 48% of southern residents are aged 65 or older, compared with 3% in A. The city's relocation algorithm considers affordable homes in order of time to the nearest staffed shop. This can concentrate retirees around new shops. Separating affordability, retail access and the ordering of moves would require additional controls. The experiment does not identify a single cause of the departures.

E finishes with the largest population and the most filled jobs. Adding local retail to B coincides with 41,759 fewer retiree exits and 28,745 more residents. However, the population falls by 4,964 in the last turn. In the south, residents aged 65 or older now account for 50.2% of the population. The concentration in both D and E warrants a check of how retirees choose among affordable homes before interpreting this as stable long-run growth.

## Phase 9D diagnostic replay

The controlled runs used frozen 9C code. We replayed the [9D price calculation](business.md#office-and-retail-rents-9d) on each sequence of archived opening stocks, catchments, hiring and served visits. Every workplace in these trials employed a single sector. This allowed payroll reconstruction using the filled jobs by qualification and office pay premium. Each subsequent ask used its own case's previous quote. The estimates never affected an assignment or a decision. Means below are weighted by active positions in the last assignment, in medium daily wages per job space. Loss share counts retail positions on blocks where the sector has a negative estimated margin.

| Case | Office ask | Office margin | Retail ask | Retail margin | Retail loss share |
| --- | ---: | ---: | ---: | ---: | ---: |
| A | 0.202 | +0.303 | 0.192 | +0.236 | 12.5% |
| B | 0.202 | +0.305 | 0.199 | +0.292 | 3.8% |
| C | 0.200 | +0.294 | 0.197 | +0.229 | 8.3% |
| D | 0.202 | +0.303 | 0.193 | +0.245 | 13.8% |
| E | 0.202 | +0.310 | 0.197 | +0.268 | 7.4% |

In A the estimated retail loss share fell from 40.0% in the opening turn to 12.5% in the last turn. A positive citywide margin can coexist with individual loss-making districts. The 1.5-visit rule remains the sales threshold for operating support. The margin estimate can differ because it also uses actual staffing, qualification pay and the local rent quote.

## Run scope and limits

- Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5` with local changes. Opening city SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The previous A run was reused after verifying the opening data and model source hashes. B–E ran sequentially against that same model. Each case used eight in-memory two-year commits with fractional hiring, adaptive routes and estimated spillback. The representative day uses 144 ten-minute intervals. There is no physical propagation step.
- Opening hiring, visits, active positions and mean commute agreed before development. No outcome thresholds were used to tune the experiment. No empirical comparison was available (GP-027 NOT_MEASURED). These are statistical estimates with no physical stranded-vehicle ledger.
- All 40 turns reached the 30-round ceiling unsettled. The lowest citywide share strictly below 90 minutes was 92.27%. In the last E review, about 2,943 workers were above 90 minutes. The worst absolute accounting residual for residents, positions, built and idle spaces, visits and workers was below 2e-9 in the respective units. Analytical service excess was below 1e-7. The largest pending estimate was below 0.000003. Held demand, residual offers, deferred requests and reported unmet shopping visits were zero. There were up to 0.0051 unresolved visits and 0.00064 unresolved workers. Reconstructed payroll matched resident earnings within 1e-8.
- The .NET 8 Release runs totalled 1,720.5 seconds including the previously measured baseline. Times for A through E were 264, 268, 357, 454 and 377 seconds, respectively. Individual turns took 26.7–71.0 seconds from snapshot construction through commit. This excludes build, load, file output, the UI and the separate pricing replay. Calling-thread allocations totalled 44.45 GB cumulatively across all 40 turns. Peak memory was not measured. Background load varied, so timings do not establish which case is intrinsically faster.
- A fresh GP-096 preview on the 9D build took 43.94 seconds from snapshot construction through development, excluding commit, with 1,027,336,944 calling-thread bytes allocated. It reproduced A's first-turn filled positions, mean commute, below-90 share, openings, new construction and 9C business totals to 1e-6. Both sector summaries matched the replay to 1e-6. The mean asks were 0.189 for offices and 0.173 for retail.
- Use [the benchmark instructions](validation/README.md) to repeat the five scenarios in the current game. The original measurements used a separate Release harness and were taken before the in-repository benchmark was added. The new benchmark includes the rent reports directly.
