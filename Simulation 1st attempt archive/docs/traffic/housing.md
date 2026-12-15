# Household budgets and local housing needs (7C–7D)

## Portable retirement housing equity

[GP-110](business.md#retirement-housing-equity-gp-110) adds a housing-only allowance to the owner share of retired households. The cash budgets below still govern spending on essentials. The housing limit includes the separate credit for eligible groups, including relatives in a pooled family. The prior 9D.7 comparison keeps cash-only bidding.

## 9D.5 and 9D.6 · Local rents and smaller rentals

The [Uniform zoning study](housing-market.md) separates pricing, conversions and admission timing. These are provisional game rules. A review range for people per occupied home or for commuting time never enters the price.

**9D.5.** Developing turns still use the local bid distribution, the block's comparable rent and the same reserve prices. For demand short of supply by a fraction `s`, the comparable weight is now `0.65 / (1 + (s / 0.10)²)`. Demand at or above supply gets the same 65% as before. At 1% vacancy the weight is 64.36%, at 10% it is 32.5% and at 30% it is 6.5%. The shallow slope near full occupancy reduces the response to small changes. With price history, close 35% of the gap from the last committed ask to the target per two-year turn. A new quote starts at target, subject to the existing larger-substitute caps. The economic monitor and final census both read the same opening history. GP-105 and the frozen price controls retain the earlier curve and 50% step.

**9D.6.** A block tracks the fractional count of eligible vacant family homes at the last close separately from its pending demolition. With measured floor area, take the mean family dwelling and split it equally only when each half is at least 30 m² and below 80 m². Under the existing family threshold of 80 m², the original must therefore be in [80,160) m². Each half below 50 m² is compact, otherwise standard. Use the existing quote for that size when available. For a new size use the larger of its reserve and the family ask divided by √2, following the comparable rent's square-root area rule. The first quote enters price history.

- Protect local size needs, incumbents and all actual housing grants. Only vacancies overlapping the previous observation qualify. This is a conservative statistical overlap within a block. A home still reserved this turn cannot convert.
- Count outstanding local bids able to use and pay for a smaller rental, excluding successful relocations, independent retirees who leave and bids with an affordable vacancy available. Retirees still need shopping within 1,800 seconds round trip. No remote demand forecast or automatic admission is credited.
- Split at most half that demand in original homes. This creates two rentals per split and adds one net dwelling without changing the construction fraction, usable floor, parking or residents. New rentals enter the next allocation. As elsewhere the closing size fit is a statistical estimate, without a lease ledger.
- Apply demolition to the remaining persistent surplus with the 10% turnover allowance. A proportional removal of the old building also removes the corresponding share of older conversions. Additional construction follows the original design. The dwelling balance is opening homes plus gross construction plus splits minus removals. Store conversion count, prior eligible vacancy and area on the placement. Incompatible residential redesigns reset this overlay. Previous turn restores it.
- In a zero-arrival turn with participating workers the turn report groups offers by the strongest employment access found across both admission passes. It shows built vacancies and possible construction separately. A feasible job with affordable housing still needs capacity. The shortlist includes up to eight employers per address per pass. The report distinguishes absence of jobs, missing routes, long commutes, unknown costs, parking and unaffordable shortlisted offers. The commercial basket affects household budgets, while the strict shopping test applies to retirees.


## Household size and shared homes

**Map** shows the current population. **Growth** on a preview or a saved turn shows the closing result after births, deaths, exits, moves and arrivals. The housing and budget maps describe the earlier census before development.

- **Household** counts everyone sharing an occupied dwelling as one household, following the [US Census definition](https://www.census.gov/programs-surveys/cps/technical-documentation/subject-definitions.html). People per household divides the total household population by occupied homes across the city. All modelled residents live in the housing sector. No population, zero occupied homes or incomplete coverage gives no average. Review outside 2.5–3.5 without adjusting behaviour.
- **Potential households** count separate groups before sharing. After sharing, each housing group requests one home. A shortfall counts groups beyond local supply. Size mismatches and unaffordable homes remain separate. For example, 200 single adults forming 30 roommate pairs need 170 homes. With 100 built homes there are 100 households, 2 people per household and a shortage of 70. Vacancies elsewhere cannot erase the gap.
- **Map** shows a compact summary. Hover over the household figure for the breakdown. Growth and block details show adult children, other relatives, two-guest families, roommate pairs and trios, retirees with relatives and demand after sharing.
- Full placements and entrants use the year's reference population per requested dwelling. Entrants still use the existing employment, budget and access screens. Residents and arrivals are statistical groups. Each relocation takes one suitable unit. After the age profiles blend, the closing census recomputes demand, so its household composition may differ from the bids that moved.
- Format 2 retains the old resident-capacity fields as a scale for fractional construction and pending removal. Named designs use these ratios to recover dwelling counts. Their old headcounts impose no maximum on the population. Geometry with missing dwelling data retains the previous fallback. Earlier archived reports have no closing household summary.

### Occupancy and additional demand (GP-152)

The map, growth reports and housing panel use three measures. Sum local counts before rounding. Effective demand is a subset of latent demand, so never add them together.

- **Occupied households** count one per occupied dwelling. This remains the smaller of current requests and built units, including incumbents in unsuitable or expensive homes.
- **Latent housing demand** counts current groups beyond local stock plus the net additional households formed under favourable conditions. Hold population, ages and partner groups fixed. Apply the existing lower response limit (−50% of baseline participation rates) to all four sharing channels and repeat host and roommate allocation. Count only positive net splits. This scenario keeps some voluntary sharing. It is a preference proxy, not a local survey of willingness to move.
- **Effective housing demand** screens these additional households at the latest local asking rents. The game has no tenant identities. For the current unit gap, assume groups without a separate dwelling have the same size and budget distribution as all local bidders. Multiply the gap by the fraction able to bid for a suitable home before competition. A missing size contributes to unassessed demand. For net splits, identify the decline in older guests up to the number of splits. Treat the rest as working-age departures. Apply each pool's individual affordability rate at the cheapest quoted suitable dwelling. A roommate pair contributes one possible departure, a trio two. Guests keep only personal resources and any portable senior credit. They reserve their own essential spending and commute cost. The screen does not check whether the people left behind can keep their dwelling.

A forecast uses its final pre-development bids. Closing and map counts apply the latest measured local affordability rates to the current mix, so moves and construction can make those rates less representative. Missing quotes or budgets leave the affected part unmeasured. Partial results show the affordable subtotal and the detail gives the number without a comparison. No estimate means the corresponding data are unavailable. A measured zero means no qualifying demand. A size mismatch by itself does not create another household. These diagnostic estimates do not change rents, moves or construction.

Format 2 keeps the original JSON field `households` for demand, `occupied` for census households and `sharing` for residual shortage. New summaries include `shared` and optional `independence` estimates. Old reports preserve their original counts without reconstructing past relationships.

## 9D.1–9D.3 · Shared living

Starting with the [existing age, partnership and separation schedules](households.md), compute these reference shares per block. Each additional adult joining a household reduces demand by one dwelling. Phase 9D.4 adjusts the shares in developing turns.

| Age | Living with parents, share of the age band | Roommate participation weight among remaining singles |
| --- | ---: | ---: |
| 18–24 | 66% | 70% |
| 25–29 | 39.5% | 60% |
| 30–34 | 22.4% | 45% |
| 35–64 | 6.6% | 22% |

- The parental rates approximate the [2019 LA survey comparison](../../tools/la-preview/households/README.md). These are global game defaults. The other new weights are provisional. GP-027 remains NOT_MEASURED.
- First place up to 14% of seniors with relatives, limited by unpartnered seniors, adults aged 25–54 and host couples. These couples host one senior. Other couples, including parents of dependent children, can host up to two working-age guests. Adult children are capped by working-age singles, adults aged 35–64 and available slots. For the oldest band require both a 35–46 and a 53–64 population pool. Ages are aggregate proxies without family links.
- A quarter of remaining singles seek a place with other relatives, subject to remaining slots. Group 40% of working-age guests into twos, increasing this fraction only when hosts are scarce. Count each hosting couple once for dwelling size. Every hosting household requests a family dwelling.
- After subtracting adult children, weight the four age bands by 1, 0.8, 0.6 and 0.3 to approximate the age distribution of singles. Apply the weighted roommate rate to singles left after family placements. Allocate 70% of the pool to possible pairs in standard homes and 30% to possible trios in family homes. A trio saves two dwellings.
- Family members pool incomes. Each roommate keeps an independent budget for goods and travel. Equal shares limit the bid to the group size times the weakest individual limit, including after a job change. Three- and four-adult groups use staggered income distributions to preserve each member's marginal share without enumerating every combination. This introduces correlations between members.
- A family with a retired relative looks together for an affordable home within 1,800 seconds round trip of staffed shopping. Each employed adult needs feasible work within 5,400 seconds round trip. A compulsory search favours nearby alternatives. Moves reserve one home and all jobs, moving the retiree with the family. The retiree has no work obligation. The existing four-year rule applies to the retiree if the family remains stuck, without forcing the workers to leave. Waiting counts are statistical, separate from independent retirees and restorable on rewind. Missing coverage or a movement cap alone cannot trigger exit.
- GP-103 exercises formation, independent budgets, joint mobility, recovery, commute eligibility, reload and rewind. GP-101 tests occupancy independently of potential demand. See the [validation registry](validation/scenarios.json).

## 9D.4 · How rents change living arrangements

A rise in rent can delay leaving home. When rents fall or incomes rise, more adults can seek their own place. The **Rent effect vs age alone** line in Growth, block details and the map household tooltip compares two estimates for the *same* local age profile. It counts the difference in requested homes, independently of construction or migration. An extra request might remain unmet. A household in the census still means one occupied dwelling, and the 2.5–3.5 review range never changes decisions.

1. For each block, take the cheapest committed ask among still-built homes suitable for one person. A larger home can substitute if its rent undercuts a new quote. Use a first construction quote where applicable. With no valid quotes retain the previous adjustment. New populations start with the reference rates.
2. Use each statistical adult's own sustainable rent limit after essential costs and travel, including the permanent-income cap. With rent `R` and limit `L`, calculate `g = (R − L) / max(R, L)` before aggregating. From version 1.6.0 the signal is `g × (1 + SharingSensitivity × (1 − |g|))`. The provisional sensitivity of 1 doubles the slope around break-even and leaves the endpoints unchanged. At half the budget the signal is −0.75. At twice the budget it is +0.75. The result is positive when a solo home exceeds the budget. A doubling and a halving relative to the limit yield equal and opposite signals. A zero budget and positive rent produce +1.
3. For an increase in pair sharing, half the standard or larger ask must fit that adult's budget. Trios independently test a third of the family ask. For family sharing, weight the positive signal by the host combinations that can cover a family dwelling with their pooled resources, including the costs of dependants. Use a single working-age guest as the marginal affordability test for both adult children and other working-age relatives. Actual bids include both guests when present. If neither option is affordable, that combination retains the positive part of its previous adjustment. This avoids inferring new independent households from a surge in the cost of shared homes. A negative signal can support living independently even without an eligible shared unit.
4. Average the signals separately for working-age family guests, pairs, trios and retired relatives. Each sharing rate moves halfway toward its reference rate times `1 + 0.5 × mean signal` per two-year turn. This provisional smoothing limits long-run adjustments to ±50% of each age rate. The previous adjustment comes from the opening stock. Every economic observation and repeated preview starts there. Only commit advances the adjustment. Reapply the rates to the closing age mix after migration, respecting host and participant caps.
5. The adjusted groups bid for actual units. All existing rent, size, budget, work and shopping limits still apply. The model samples local income groups statistically after deciding the counts. It does not assign identities to new roommates or guarantee that a group can win a home. A proportional part of the unpartnered retiree wait follows any transition between solo and family living. Eligibility for departure still requires unresolved need over two committed turns.

The [response calculation](../../src/Model/SharingResponse.cs) uses block-level income groups and existing price history. It adds no network searches. The [GP-104 tests](../../tests/SharingTests.cs) hold the population and jobs fixed, sustain a rent increase for 12 steps, then reverse it for 12 steps. They also check missing prices, affordability of the shared alternatives, wait accounting and conservation. Separate history tests cover preview, commit, save, reload and rewind.

### More demand from existing residents · GP-153

The [fixed-population checks](../../tests/SharingTests.cs) use 20 residents aged 27, 60 aged 46 and 20 aged 72. All working-age adults earn one medium base wage. The individual working-age rent limit is 0.3075 wages per weekday.

After one high-rent step the block requests 48.55 dwellings. Keep family rents at 0.48 and add 20 compact dwellings. With an initial asking rent of 0.48, the next step requests 47.18 dwellings. With a rent of 0.16 it requests 53.06. The 5.88 additional requests reduce remaining latent demand by the same amount at unchanged population and income. Supply is ample in this example. In a constrained block some requests can remain unmet.

A separate supply test lets the rent market set prices from the same opening bids. Adding 30 compact homes to 48 family homes lowers the cheapest ask from 0.4570 to 0.0916 and increases next-step requests from 48.90 to 55.99. This measures the first response before further repricing. The [developing history test](../../tests/TurnHistoryTests.cs) checks repeat previews, commit, save, rewind and replay with fractional hiring, spillback, adaptive routes and shopping feedback. The response is local to the block and uses only prior quotes. Adding housing elsewhere does not directly reduce this block's solo ask. The estimates are gameplay assumptions, without empirical calibration of the response.

### Historical uniform zoning intervention · 2006–08 (before expanded sharing)

The [price-responsive run](validation/rent-sharing.json) uses the same opening city and method as the [age-only run](validation/shared-households.json) below. Both verified the opening city hash before and after the calculation. The results describe two versions of the same turn.

| Closing measure | Age only | With rent feedback |
| --- | ---: | ---: |
| Residents | 777,990 | 777,990 |
| Adult children with parents | 66,699 | 68,658 |
| Roommate pairs | 8,527 | 7,976 |
| Retirees with relatives | 10,199 | 10,942 |
| Homes needed | 326,843 | 324,691 |
| Occupied dwellings | 305,593 | 305,312 |
| Local shortage | 21,250 | 19,379 |
| People per household | 2.55 | 2.55 |
| Homes built | 1,855 | 1,966 |

At the new closing age mix, the price adjustment reduced demand by 2,152 homes relative to age alone. The shortage fell by 1,871 across the two runs. More family sharing coexisted with fewer roommate pairs. Turn-end development and local vacancies also changed. The estimate still had 51,407 retirees waiting, 7,420 retiree exits and zero outside arrivals. A smaller housing gap alone cannot establish improved welfare.

One .NET 8 Release sample on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5` took 86.19 s from snapshot to in-memory commit including 2.08 s of development. Calling-thread allocations were 1.194 GB cumulative. Compilation, loading, saving outputs and rendering were excluded. Peak memory was unmeasured and background load uncontrolled. This is a functional comparison, with no speedup claim. The 367-block city hash was `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. Fractional hiring with adaptive routes and spillback estimates used 144 ten-minute service bins and 19 metering periods. The travel report matched the age-only run exactly, including the unsettled status after 30 rounds, 44.9 minute mean, 7,315 final over-budget jobs, pending volume below 0.000002, unmet shopping below 1e-9 and zero held, deferred and residual offers. Physical stranded vehicles and empirical accuracy remain unmeasured.

### GP-102 · Uniform zoning with age-only shared living

Two in-memory runs of 2006–08 on 367 placements reproduced identical growth and travel totals. Both verified the opening city SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C` before and after the test. Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. See [the repeat report](validation/shared-households.json) and [run instructions](validation/README.md).

| Measure | Opening | Closing |
| --- | ---: | ---: |
| Residents | 774,492 | 777,990 |
| Potential households | 407,448 | 412,267 |
| Adult children with parents | 65,484 | 66,699 |
| Roommate pairs | 8,301 | 8,527 |
| Retirees with relatives | 10,127 | 10,199 |
| Homes needed after sharing | 323,535 | 326,843 |
| Households in occupied dwellings | 301,470 | 305,593 |
| Additional dwellings needed locally | 22,065 | 21,250 |
| People per household | 2.57 | 2.55 |

The previous model already averaged 2.52 residents per occupied home. Most of the change in the headline from 1.89 reflects the corrected denominator. The larger behavioural change is that sharing combines 85,425 potential households with other groups at closing. Adult children account for about 78% of these combinations. The remaining gap measures local quantity only. This single city does not validate the rates or rule out unmet needs for suitable sizes or affordable housing. There were 2,688 retiree moves, 52,167 retirees waiting, 7,420 retiree exits and zero outside arrivals.

The .NET 8 Release runs took 141.54 and 77.96 s from snapshot through in-memory commit, including 0.85 and 0.46 s of development. Both allocated about 1.19 GB cumulatively on the calling thread. Peak memory was unmeasured. Building, rendering, loading and writing files were outside the timed work. Background load varied, including concurrent builds. Use these as observations only.

Fractional hiring with adaptive routes and spillback estimates remained unsettled after 30 rounds. Both used 144 ten-minute service bins and 19 metering periods. The mean daily commute was 44.9 minutes, 97.85% strictly below 90 minutes and 7,315 above the budget on final review. Pending estimates were below 0.000002, unmet shopping below 1e-9 and maximum service excess below 1e-12. Held, deferred and residual offers were zero. There was no physical loading or measurement of stranded vehicles.

### GP-102 · Uniform zoning before shared living

One local 2006–2008 turn on 367 placements. The city SHA-256 was `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C` before and after the test. The working tree was based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The .NET 8 Release test used fractional hiring with adaptive routes and spillback estimates, 144 ten-minute service bins and 19 metering periods. The [local experiment output](validation/dwelling-results.json) includes the accounting totals.

| Measure | Opening | Closing |
| --- | ---: | ---: |
| Residents | 774,492 | 777,961 |
| Statistical households | 407,448 | 412,246 |
| Occupied dwellings | 306,812 | 308,725 |
| Households lacking a separate local dwelling | 100,635 | 103,521 |
| People per household | 1.90 | 1.89 |
| People per occupied dwelling | 2.52 | 2.52 |

The old review flagged household formation. The original cohort rules for partnering, retirement and separation estimate separate households regardless of housing affordability. Investigate these assumptions before drawing conclusions about the missing units. This run measures the difference between occupancy and household size. It cannot attribute it to a particular rule or establish real-world accuracy. GP-027 remains NOT_MEASURED.

The estimate was unsettled at the 30-round ceiling. Mean daily commute was 44.9 min, with 97.85% strictly below 90 min and about 7,315 above it. Estimated pending volume was below 0.000002, unmet shopping below 1e-9, maximum service excess below 1e-12 and held volume, deferred demand and residual offers zero. Physical stranded vehicles were unmeasured.

Snapshot through in-memory commit took 168.16 s including 0.65 s of development. Compilation, loading, saving output and rendering were excluded. Calling-thread allocations were 1.018 GB cumulatively. Peak memory was unmeasured. Background build and rendering load varied. This single run is not a controlled performance comparison.

GP-071 and GP-076 retain their explicit ten million opening inhabitants as a fixture input. Their vacancy check now uses the local excess of dwellings over households. Even after natural decline, household demand exceeds the four million homes in this control. Original fixed employment checks and reference files remain in place.

## Housing maps

Open **City simulation → Preview turn → Housing**. Choose **Housing budget**, **Unit and size gap** or **Vacancy**. Hover to compare blocks. Select one and scroll down for income bands, spending and the mix of homes. The zone editor shows the usable area and size of each residential design.

These maps answer different questions. A block can have vacant studios and still need family homes. A fully occupied block can also have more households wanting to live separately than homes available. The gap measures demand for suitable homes after voluntary combinations. It cannot tell us how many residents are homeless. [Phase 7E](rents.md) compares this gap with the one at estimated asking rents.

## 7C · Household budgets

Use [7A–7B](households.md) income and population after departures and the final hiring check. This happens once per block, outside the feedback rounds. All amounts are weekday indexes. In the interface a medium base wage is 100. In the model and benchmark file it is 1.

- **Current cash** pools wages, capital income and transfers within families. Roommates retain separate spending limits. Split each skill into hired and unmatched adults for this calculation. Only hired adults receive their group's actual payroll divided across its hires. Retirees and non-participating adults keep their own rates. The five income bands continue to use smoothed, household-size-adjusted permanent income. A household may have a high permanent income and little cash this turn.
- **Goods** require 15 points per resident at the reference price, including children. This corresponds to 0.30 baskets at half a reference wage. Use the actual mix of planned shopping destinations for the served share. Reserve the upper price factor of 1.03 for missing or unpriced visits. With shopping disabled, the full allowance uses that reserve. Fewer visits cannot eliminate basic needs. This allowance gives no credit for a purchase or service.
- **Travel** reserves 5 points per employed worker times the attendance fraction. This flat cash allowance excludes lost time. It does not duplicate the travel-time penalty or imply a fare or distance-based cost.
- **Housing limit** for a family or individual is the smaller of 30% of household permanent income and current cash left after goods and travel, floored at zero. Record a shortfall if essentials exceed cash. Any positive remainder above the limit is flexible. Report means over all measured households, including zero limits. The mean gap uses only households short of essentials.

These values are initial game parameters in [HouseholdBudget.cs](../../src/Model/HouseholdBudget.cs). For example, a single worker with 100 current and 100 permanent points, full attendance and reference prices sets aside 15 for goods, 5 for travel and up to 30 for housing. That leaves 50 flexible. Losing the job can reduce the housing limit to zero even while permanent income remains positive.

Compute the limit and deficit before adding households together. The identity is `cash + shortfall = goods + travel + housing limit + flexible`. A neighbour's surplus never clears another household's deficit. Each band retains its own totals and demand by minimum size. Partners are sampled independently from the local mix. Up to eleven adult groups and their pairings are evaluated per block. Participation overrides in excess of estimated working-age adults pool wages and travel across available adult slots. Unsupported children or workers with no adult slots make the budget unavailable.

## 7D · Housing stock and demand

The zone editor specifies **Dwellings** per lot and **Living space per dwelling** in m². Multiply filled land by dwellings per lot divided by lot area, then add units and usable floor of each size across nested templates. Parking follows the dwelling count. Older zone files convert once on read by multiplying the former people and area per person. Existing city residents and built fractions are retained. The following thresholds and minimum space requirements are scenario assumptions.

| Home size | Usable floor | Minimum need |
| --- | --- | --- |
| Compact | Below 50 m² | Solo adult or single retiree |
| Standard | 50 to below 80 m² | Couple without dependent children, retired couple or a separated parent hosting visits |
| Family | 80 m² or more | One or two parents living with dependent children |

A separated parent pair needs one family home and one standard home. The children contribute once. Two independent calculations use the same built stock.

1. **Vacancy** is built dwellings less the number occupied. Up to one dwelling is occupied per demographic household. Allocate suitable units first. Existing households without a suitable size can occupy an unsuitable leftover unit, starting with the largest. Their size gap remains visible. Each shared home contributes only once to occupancy and rental value. Unbuilt land contributes no vacancy.
2. **Local fit** tries to give each estimated household one suitable built unit, considering all homes on its block. Start with the largest needs and use the smallest adequate homes first. Smaller households can use larger units. Each home is available once. The unit gap is the positive part of households minus built homes. The additional size gap is remaining unmet demand beyond that unit gap. Spare units after this test can still be occupied in the scenario.

Sum local gaps across the city. Spare homes elsewhere cannot offset a local gap. A known count without size information supports vacancy and the unit gap only. Legacy or mixed geometry with unknown unit counts keeps that uncertainty. The size map covers only assessed households. Grey blocks have no relevant denominator or lack the required inputs.

Optional fields in format 2 retain the last committed census. Older saves can derive housing stock from saved designs. **Preview turn** leaves the city unchanged. **Next turn** saves the new estimates. Editing stock invalidates pending previews. The [development pass](development.md) uses these estimates after the current turn's employment and traffic checks.

## Validation

[GP-063 and GP-064](validation/scenarios.json) cover pooling, transfers, income shocks, missing prices, participation, vacant and unsuitable homes, parent separation, nested templates, stock edits and save/reload. GP-027 empirical validation remains NOT_MEASURED.

### GP-065 · Distributed city

The [recorded run](validation/budget-results.json) used the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, Windows, .NET 8 Release and one sequential model worker. It uses [GP-062](households.md#gp-062--distributed-city) with 1,600 compact, 1,400 standard and 1,000 family homes per residential block. All four million dwellings start built and occupied. The 2020 fixture has 2,000 blocks, 10 million residents and five million positions.

| Input | SHA-256 |
| --- | --- |
| Year, planning sites, settings and active sectors | `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6` |
| Zoned units by size in placement order | `0A0F7186ACF6B213589C0E5835FD99B5F0427BBC77EEF42D985264024D753815` |
| Age schedule file | `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774` |

One cold sample took **162.19 s** from snapshot through commit, including 13.27 s of preparation, five hiring rounds, final review and census. Work routes were fixed, with bounded local queues and 144 ten-minute bins compressed to 19 pricing periods. Allocation was 9.05 GB cumulative on the executing thread. Peak process working set was 1.55 GB. Fixture generation, input hashing, compilation, result aggregation for the test, disk saves and rendering were excluded. Other processes were uncontrolled. This met the 180 s review target once. The sample cannot establish a speed change against the earlier 173.90 s run.

- The 5,663,138 estimated households need 1,663,138 more units locally. With the given mix there is no additional size gap and no scenario vacancy. About 1,292,836 compact, 244,078 standard and 126,225 family needs remain unmatched. The average housing limit is 34.77 points and 20.18% of households cannot cover all essentials under these assumptions.
- The GP-062 reference travel hash, employment, payroll, mean commute and unmet shopping checks passed. There were 3,803,443 hires, 1,196,557 unmatched workers, as many unfilled positions and zero exits. Of those hired, 99.98% had a round trip strictly below 90 minutes, covering 76.06% of positions. About 633 exceeded the threshold in the final check. The mean was 16.68 minutes, below the 55–65 minute target. The solver remained **unsettled**.
- Peak planned wait was 600 s. There was zero end backlog, zero pending offers, about 13 unresolved metering offers, 21,848 deferred gate offers, two spillback risks and less than 1e-7 unmet shopping visits. No physical time step, loaded vehicle stocks, held or stranded vehicles, or actual returns were measured.

To write a new `budgets.json` outside the reference registry, run the opt-in test.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP 'megablock-budgets'
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter 'FullyQualifiedName~HouseholdTests.BudgetMetropolis'
```
