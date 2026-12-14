# Los Angeles 2019 opening household audit

Read-only comparison for the original populated opening city before the [density migration](../README.md#density-and-construction) (SHA-256 `936eff7dc2209030b6c48f4256e3a6507279975738ccb3092ee1b089d60672bb`). No turn or price feedback. The opening HUD adds positive local deficits, and counts occupied dwellings as households. Before expanded sharing the reconciliation was 7,443,595 requests less 5,777,389 built homes plus 206,481 vacancies elsewhere = 1,872,687 unmet local requests, rounded.

## Expanded household formation

The [revised schedule](../../../docs/traffic/housing.md) changes household formation globally. The same opening save produces these rounded estimates with the default age seed and no turn simulation.

| Opening measure | Original | Expanded |
|---|---:|---:|
| Requested dwellings | 7,443,595 | 6,321,977 |
| Occupied dwellings | 5,570,907 | 5,363,357 |
| Vacant elsewhere | 206,481 | 414,032 |
| Sum of local shortages | 1,872,687 | 958,621 |
| Tiles with shortages | 9,992 | 8,177 |
| Adult children with parents | 1,296,958 | 2,069,447 |
| Other working-age relatives | 0 | 324,310 |
| Couples hosting two extra adults | 0 | 478,751 |
| Roommate pairs | 183,149 | 132,342 |
| Roommate trios | 0 | 37,812 |

The remaining net gap is about 544,589 homes before local mismatches. About 378,121 people share with roommates, up from 366,298. More adults stay with family first, reducing the eligible roommate pool. With local ages alone the revised model requests 6,086,640 dwellings. Its 2,225,558 adult children approach the survey estimate, while other relatives and unrelated adults remain underrepresented. The 25% other-relative rate, guest grouping, single-age weights and roommate assumptions are provisional. The model still only attaches unpartnered guests to couples. Occupancy includes forced sharing and cannot establish how many households could afford to move out.

## Opening indicators

The populated 2019 save has 5,363,357 occupied households. [Latent demand](../../../docs/traffic/housing.md#occupancy-and-additional-demand-gp-152) adds 958,621 current groups without their own home and 1,246,745 net new groups under the low-sharing scenario, or 2,205,366 additional households. Effective demand is unmeasured before the first local rent and budget estimates. The ACS affordability exercise below uses different candidates and prices and cannot fill this gap.

## Survey comparison

[ACS 2019 one-year PUMS](https://www.census.gov/programs-surveys/acs/microdata/access.2019.html) housing and person records joined by SERIALNO, occupied housing only. Use WGTP for dwellings and PWGTP for persons. Average household size divides the estimated household population by occupied dwellings. Group quarters are excluded. [Variable definitions](https://www2.census.gov/programs-surveys/acs/tech_docs/pums/data_dict/PUMS_Data_Dictionary_2019.pdf).

| Estimate | LA and Orange counties | Game footprint |
|---|---:|---:|
| Unweighted occupied records | 46,639 | 61,761 |
| Household population | 12,981,466 | 17,212,316 |
| Occupied homes | 4,372,681 | 5,614,468 |
| People per household | 2.97 | 3.07 |
| Married-couple households | 47.0% | 48.6% |
| Other family households | 20.4% | 20.8% |
| Living alone | 24.7% | 23.3% |
| Other nonfamily | 7.8% | 7.2% |
| Four or more residents | 29.3% | 30.8% |
| Three or more generations | 6.4% | 6.9% |

The grid includes surrounding counties. Weight each public use microdata area by the proportion of its 2020 Census block population inside the rotated grid using internal points. Assume uniform household characteristics within a split area. Around 3.7% of weighted grid households come from partially covered areas. These are sample estimates, with no replicate-weight confidence intervals. The grid includes low-density tiles not populated in the game.

## Original accounting before expanded sharing

At fixed game population, a local age distribution in HouseholdMix.Estimate reduces demand from 7,443,595 to 7,253,246. The survey household rate implies about 5.43 million occupied dwellings. To interpret the remaining difference, start with one home per adult and subtract one for each adult counted as joining a group. The game subtracts Together + Couples + RetiredCouples plus Shared.Combined. Separated parents each have their own dwelling. The ACS analogue subtracts adults other than reference persons. The following comparison uses the local age run, scaling survey counts to 16,653,561 people.

| Adults sharing a household beyond its first adult | ACS by relationship | Game deduction |
|---|---:|---:|
| Adult children | 2,236,578 | 1,398,264 |
| Other relatives vs older relatives only | 1,470,291 | 320,872 |
| Roommates and other nonrelatives vs roommate pairs | 713,720 | 192,984 |
| Partners vs model couple groups | 3,005,001 | 3,691,561 |

This is an accounting bridge, not four causal estimates. Couples living with another family may appear as relatives in survey data. Minor householders cause a small rounding-scale difference. Actual occupied homes and preferred separate households are different concepts. At the same age mix, the model's older relatives estimate closely matches observed parents and in-laws aged 65+ (320,083). The missing category is primarily other relatives. Do not apply a blanket increase in senior sharing.

## Independent rental affordability

Candidate adults are aged 25–64, not currently married, not in school or an identified subfamily, and classified as adult children or roommates. Use 2019 adjusted gross personal income. Compare with county gross rents for studios and one-bedrooms where the householder moved within 12 months. The grid sample contains 2,090 such rentals. Use the pooled benchmark for counties with fewer than 35 observations. Recent rents are paid rents and may include subsidies. Count at most one qualifying departure per origin using household weights. The stricter test subtracts the departing income from household income and checks the remaining household against the same burden limit using current gross rent or selected owner costs. No-cash-rent origins with unknown costs do not pass the stricter test.

| Scenario | Origin households with a qualifying adult | Both homes pass |
|---|---:|---:|
| County median, 30% | 88,413 | 49,250 |
| County median, 40% | 170,276 | 118,329 |
| 20% below county median, 30% | 142,014 | 79,070 |
| Include other non-head, non-partner adults, county median, 30% | 120,906 | 65,299 |

A separate person-weighted count without the one-departure limit gives 124,427 eligible individuals at 30%, with 72,045 also passing the origin test. Neither estimate measures willingness, actual moves, unit availability, credit requirements or rents after additional demand. Couples forming new households and lower-income unmet need are outside the central screen. These scenarios are not confidence intervals or a housing production target.

## Reproduce from repository root

Use the [preview dependencies](../README.md) and its extracted 2020 California block file. Store these Census files under `.godot/la-inputs/` as [housing.zip](https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_hca.zip), [person.zip](https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_pca.zip) and [pumas.zip](https://www2.census.gov/geo/tiger/TIGER2019/PUMA/tl_2019_06_puma10.zip). The final command reads the current data/city.json, so verify its hash first.

```powershell
python tools/la-preview/household_grid.py
python tools/la-preview/households_2019.py
dotnet run -c Release --project tools/la-preview/households/Check.csproj
```
