# GP-149 · When do extra rounds change the city?

> **Version 1.4.0 update** · [The revised travel check](../systems/employment.md) allows up to 1% of hires over budget after repricing and requires mean combined leg error below 120 seconds. Applying those checks to the saved metropolitan observations gives the first pass at update 23 (0.948% over, 99.0 seconds of error, 394 seconds to that update). This is a retrospective estimate. The study below and its CSV retain the original 1.3.0 rules. The reproduction commands use the version in the working tree.

**The 2,000-block turn completed in about 8 minutes 13 seconds of computation and remained unsettled.** From update 12 onward, citywide employment and housing outcomes were fairly steady. Extra computation still changed access across the highway, shopping service, local business assessments and some next-turn choices. The two remaining commute tests have little power to tell us when those decisions are reliable.

## Connected metropolis · 2020 to 2022

The [reference city](../../../tests/ReferenceCities.cs) opens with ten million residents, five million positions and a single highway crossing. All 30 updates ran. The first 11 failed at least one economic window condition or lacked five observations. All 19 subsequent windows passed. At **every** update, independently priced commutes had more than 0.01 worker above budget and the mean sum of absolute outward and return pricing errors exceeded 30 seconds. The unresolved worker test also failed on updates 1, 2, 8, 22, 24 and 25. Service, metering and queue checks did not block the stop.

| Update | Seconds to update | Hired | Strictly below 90 min | Above 90 min | Mean daily min | Leg error in s | Unserved visits | Eastbound hires below 90 min |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 8 | 169 | 3,395,904 | 3,307,340 | 88,564 | 45.51 | 230 | 585,030 | 2,277 |
| 12 | 230 | 3,401,087 | 3,350,590 | 50,498 | 45.81 | 148 | 558,961 | 10,173 |
| 16 | 290 | 3,398,448 | 3,356,516 | 41,932 | 46.07 | 126 | 547,718 | 7,243 |
| 20 | 347 | 3,393,762 | 3,352,859 | 40,904 | 46.35 | 119 | 527,574 | 5,252 |
| 29 | 477 | 3,391,550 | 3,365,024 | 26,526 | 46.88 | 86 | 523,870 | 10,443 |
| 30 | 491 | 3,391,921 | 3,356,984 | 34,937 | 46.98 | 90 | 522,248 | 7,002 |

Counts are rounded independently. [All 30 observations](stopping-rounds.csv) include gap fractions, forecast errors, failed checks and coverage. Timing to an update excludes the final review and close. Update 9 took the running total to 184 seconds. At the last checkpoint under three minutes, 49,644 fewer hires were below budget than at the close, 62,782 more shopping visits were unserved and no business rents were quoted.

### What the last update means

- All accepted offers met the expected daily budget. Repricing those assignments left 98.97% of hires below 90 minutes, covering 67.14% of all positions. The 90th percentile was 79.37 minutes. Of the 34,937 over budget, 30,417 were within five minutes of it, 4,520 exceeded 95 minutes and none exceeded 105. The mean excess among the affected workers was 2.41 minutes. Mean absolute error in **daily totals** was 71.9 seconds versus 90.3 seconds counting each leg separately.
- About 1,550,933 workers were unmatched and 0.0065 worker remained unresolved. Of 2,991,146 daily visits requested, 522,248 went unserved. Estimated road queues at midnight were below 0.000001 vehicle, with zero held, metering residual, deferred and shopping overlap. Maximum service excess across updates was below 1e-12. Low end-of-day queues can coexist with substantial unmet demand.
- Births (206,488) and deaths (236,002) took the population to 9,970,487. No worker or retiree exits, arrivals, moves, construction, business openings or closures occurred. Closing residents and jobs by block were identical across projections. The full stock and absence of prior loss history limit what can change on turn one. At close 246,026 retirees were waiting and 655,600 workers had next-turn priority. Businesses reported 1,035,648 positions at risk and 1,930,000 in loss-making sites. These measures overlap and should never be added together.

### What improved after the first stable window?

From update 12 to 30 the estimate lost 9,167 hires but gained 6,394 under 90 minutes. The wage bill and occupied housing rent each differed by less than 0.5%. Only 0.4% of workers and 0.2% of occupied homes were in blocks outside their respective local bands. Yet unserved shopping fell by 36,713 visits, 1.23% of all demand, and the number of waiting retirees rose by 13,718.

Update **16** was the earliest observation within all the study bands below against every later observation. That leaves about 200 seconds of potentially avoidable work, around 41% of runtime. Even then the city took 4 minutes 50 seconds before closing. Compared with update 30, absolute staffing changes summed across blocks were 98,436, absolute differences in at-risk positions totalled 185,329 and 19 block-sector margins switched loss status. The simple screen misses these effects.

The same 10,446 planned west-to-east commuters yielded between 5,252 and 10,445 under budget over updates 12–30. In the last step alone, eastbound workers under budget fell by 3,442 while city employment grew by 371. At close, 3,467 of 12,352 commuters crossing in either direction exceeded 90 minutes, about 28% compared with 1.03% citywide. The forecast for a player considering a second crossing is much less certain than the aggregate employment figure.

## Why the risk figures jump

[QuoteBusinesses](../../../src/Model/BusinessDecisions.cs) requires the **entire city's** unresolved workforce to be at most 0.01 before labour can be assessed at any site. [BusinessRent.Report](../../../src/Model/BusinessRent.cs) then requires a labour assessment for an office quote, and both labour and sales assessments for a retail quote. Where a quote is missing the model will not record a loss or support expansion on the strength of a guessed positive margin.

The size of the effect can be measured on the very same assignment. These reference cities begin with fully active retail blocks, no previous unsupported stock and 10,000 positions per retail block. With sales assessed, the sales component of [Unsupported](../../../src/Model/Business.cs) sums the positive part of active retail positions minus customers divided by 1.5 for each shop block. The remainder is the incremental staffing component after accounting for overlaps and claims. When labour cannot be assessed that component vanishes. The [next-turn record](../../../src/Model/DevelopmentPlan.cs) carries the resulting unsupported amount and loss status forward. A zero contribution due to missing assessment should not be read as a recovery.

| Metro update | Hired | Unresolved | Positions with rent estimates | Sales component | Extra staffing component | Total at risk |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 21 | 3,395,619 | 0.008 | 5,000,000 | 438,568 | 600,702 | 1,039,270 |
| 22 | 3,394,438 | 15,011 | 0 | 436,504 | 0 | 436,504 |
| 23 | 3,393,482 | 0.005 | 5,000,000 | 435,866 | 598,869 | 1,034,735 |

All three observations passed the economic window. From 21 to 22 hiring fell by 1,181 while reported risk fell by 602,766. Only about 2,064 of that apparent improvement comes from sales. The rest is lost assessment coverage. The unsupported positions signal possible action next turn. No positions closed, and loss-making positions are a separate quantity.


## Player decisions in the 200-block cities

The two original districts differ only by their highway connection. A follow-up connected arm zones the 60 formerly empty lots for 30 residential and 30 office sites with zero opening development. Streets, opening residents and jobs stay fixed. All three reached 30 updates and remained unsettled.

| District | First stable window | First update within study bands vs all later updates | Below 90 at close | Unserved visits | Leg error at close |
| --- | ---: | ---: | ---: | ---: | ---: |
| Divided | 7 | 10 | 346,067 | 19,304 | 79 s |
| Connected | 9 | 6 | 355,684 | 0 | 51 s |
| Connected with infill | 9 | 6 | 355,684 | 0 | 51 s |

The direction of the highway benefit held at every matched update from 9 to 30. The gain ranged from 7,227 to 10,642 hires below 90 minutes, ending at 9,616 using unrounded counts. West-bank residents gained 9,010 of those at close. The bridge prevented an estimated 19,215 to 22,319 missed visits daily. The divided arm had no over-budget workers at close. Its last window failed the commute tail and delay checks even though the direction of the comparison held. Unserved visits fell from 23,354 at its first passing window to 19,304 at close.

Infill let us check growth directly. Update 9 and the final close built the same 24,000 homes on the same 30 sites. All 30 new office sites developed in both projections, with 56,015 versus 56,214 new positions. The sum of absolute site differences was 1,609 jobs, with up to 454 on one site. Residents moving went from 24,084 to 24,731. Eight origin blocks switched between sending some movers and none. These differences matter more if the player is choosing a site than if estimating citywide growth.

## What should determine a stop?

1. **Keep the hard checks.** Continue enforcing legal routes, expected hiring eligibility, shared capacity, metering and accounting. Treat missing information separately from measured zero. The current 90-minute rule and every game threshold are unchanged.
2. **Fix disappearing business assessments first.** Test bounding how much unresolved labour can affect each reachable workplace and its margin. Retain uncertainty when it could change an opening, cut or loss decision. A tiny residual elsewhere should not erase a whole district's economic history.
3. **Judge the economy and the corridor separately.** Keep the five-update window as an initial screen. Check shopping demand served, assessment coverage, local staffing and the decisions that persist into the next turn. Report over-budget mass, severity and errors in each direction, with a separate warning for unstable access on the affected corridor. Near-zero excess headcount and a 30-second leg error are useful precision diagnostics but poor sole vetoes on a strategic forecast.
4. **Validate any faster stop prospectively.** The retrospective update 16 uses future information. As a check, requiring the existing window, full business quotes and unresolved workers within tolerance throughout the last five updates, and unmet visits varying by less than 1% of demand would first pass at 14 in the metropolis and 9 in both ordinary districts. The metropolis and divided arm would still slightly exceed the shopping band against the close. This exploratory rule also misses the subsequent loss of quotes. Test a proposed rule over subsequent turns with carried losses, vacancies and different crossings before adopting it. A faster solver is still needed for a three-minute turn.

## How to read the comparison

GP-149 uses version 1.3.0 of the live developing **Fractional + spillback + adaptive routes** turn, with shopping feedback, shared roads, pay-aware bidding and the normal 5,400-second daily hiring rule. It changes no stopping or behaviour rule. The statistical estimates have no independent empirical calibration here.

[DecisionStudy](../../../tests/DecisionStudy.cs) observes each update on the same opening stocks after the network prices that assignment. It reads both observed commute legs, projects wages, prices, household and business decisions, and records the local outcomes. Only the normal final turn commits to an in-memory reference city. No projection feeds the next update. These rounds are alternative estimates for the same two years. No player saves are touched.

The existing [economic window](../../../src/Model/EconomicStability.cs) considers five observations. It tests city employment, daily mean and 90th percentile commute, the share strictly below 90 minutes, total delay, and how much of the city has stable employment rates and residential land values. A passing window also needs the [other stopping checks](../../../src/Model/EmploymentFeedback.cs) and [independent review](../../../src/Model/CommuteOutcomes.cs). On this path the older comparison-method conditions such as a 1% cap on reassignment are **not** a separate stopping requirement.

The two commute checks ask different questions. Eligibility uses the sum of expected outward and return travel time and accepts exactly 90 minutes. Independent review flags more than 0.01 worker above budget on the resulting assignment. It also checks the worker-weighted mean of the sum of the two absolute leg errors against 30 seconds. A two-minute error going out and a two-minute error in the opposite direction coming back count as four minutes even if the daily total is correct.

### Review screen for this study

The last update provides a finite reference. Equilibrium remains unverified. [The analysis script](../../../tools/traffic/stopping_study.py) compares each earlier observation with the close and also counts how many later observations differ materially from it. The [predeclared study bands](../../traffic/validation/scenarios.json) are for investigation only.

- Flag a change of at least 1% in hires, hires strictly below budget, the wage bill or total occupied residential rent. Use 1% of requested visits for the absolute change in unmet visits.
- Sum absolute changes in projected closing residents and jobs across blocks to prevent offsetting gains and losses. Compare with 1% of the respective closing stock. A resident moved between two blocks can contribute twice.
- Require at least 95% of workers in blocks whose employment rate differs by less than three percentage points, and at least 95% of occupied homes in blocks with a measured land value changing by less than 5% relative to the lower value. Weight by the later observation.
- Inspect staffing, at-risk positions, profitability, quote coverage, access by bank, crossing demand, retiree needs, job preferences and construction separately. They do not all enter either the exploratory screen or the game's economic window. A missing business quote cannot establish a profit or a loss.


## Reproduce

Local working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, including the uncommitted simulation and test files. Model hash `8A74CB0CD75542B200285FEA19119B0588CAAF81A1FB09F1F189AEF128FABB04`. One full run per arm, Release .NET 8, single-threaded feedback, 10-minute bins. The district arms share a test process in connected, divided, infill order. Cumulative calling-thread allocations exclude the observation callbacks. Peak working set includes them and earlier work in that process.

| Arm | Opening hash | Seconds including observations | Seconds excluding observations | Allocated GB | Peak GB |
| --- | --- | ---: | ---: | ---: | ---: |
| Metro connected | `F7ADFAF24F5620E6BF23D6D4249243BE343AD08B4AB7144541E14D6B2D112079` | 542.51 | 492.94 | 27.26 | 2.97 |
| District connected | `5F7B87E4645CC2E43EA7C19EBD7D185013B8926BA4093975F46AF0605FE94032` | 18.89 | 13.80 | 0.98 | 0.43 |
| District divided | `D190C547128D7723FC532F0760ECA4BA7B9B3DB5FC072934B63CA7B531157C7B` | 10.52 | 6.81 | 0.78 | 0.44 |
| District infill | `1C806344B99B272F87276EF9F765CF1BA91AFF88612BC71F9AB95A8036EDA128` | 14.19 | 10.01 | 0.99 | 0.44 |

The stopwatch runs from snapshot construction through in-memory commit, excluding reference city creation and final file output. The callback subtraction approximates normal runtime. It cannot remove effects on garbage collection, caches and JIT compilation. The two ordinary districts reproduced the previous 60 non-timing feedback records, independent reviews and growth totals exactly. All four final projections matched their own actual development totals and mean absolute leg errors. This is a statistical planning estimate. Independent empirical accuracy remains unmeasured.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path (Get-Location) ('.godot/stopping-' + [guid]::NewGuid())
& 'C:/Program Files/dotnet/dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.MetropolitanStopping
& 'C:/Program Files/dotnet/dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.DistrictStopping
python tools/traffic/stopping_study.py "$env:MEGABLOCK_RESULTS/metro/Connected/stopping"
python tools/traffic/stopping_study.py "$env:MEGABLOCK_RESULTS/district/Connected/stopping" --csv
python tools/traffic/stopping_study.py "$env:MEGABLOCK_RESULTS/district/Divided/stopping"
python tools/traffic/stopping_study.py "$env:MEGABLOCK_RESULTS/district/Connected/infill"
```

Per-round JSON is local evidence under the selected output directory. In the CSV, `review` lists differences from the close outside the study bands, `laterFlags` counts later updates outside the same bands, and `coverageChangesLater` records a later change in quoted positions. `crossingBelow90` is west-to-east. `crossingAboveBothWays` includes both directions. Counts are fractional. Blank loss positions mean assessment was unavailable.
