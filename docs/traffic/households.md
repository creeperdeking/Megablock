# Households, qualifications and earned income (7A–7B)

## Try a turn

Open **City simulation → Preview turn**. The city summary reports estimated household counts by income class. Select a block and scroll down to inspect workers, openings, earnings and family composition. A block can have many openings and many unmatched workers simultaneously.

In the block editor within City simulation, keep automatic qualifications or choose **Custom qualification weights**. Each column gets normalized independently. For example, set worker weights to 20, 40, 30, 10, 0 and use only the last job row. Local workers cannot fill those jobs. A column of zeros restores the automatic estimate for that side. The legacy two-share control is still available. Editing a placement changes only that copy. Saving starts a new turn preview, including wages. **Next turn** commits the projection once and advances two years.

These are uncalibrated statistical planning estimates. The census precedes [end-of-turn development](development.md). The fixed shopping comparison, single-group averaging experiment and physical LTM runs retain their own inputs.

## 7A · Population and households

- The opening distribution for a placement without history comes from the current city year and the existing [age schedules](../../tools/age-pyramid/src/usSchedules.json). An old city receives no retroactive economic history. Subsequent turns start from the saved local male and female single-year age shares through 100+. The city pyramid weights each profile by its current residents and rounds only at display time.
- Ordinary developing turns project ages first, cap the workforce at ages 18 through 64 and account for children accompanying proven worker exits. [Retiree moves and departures](development.md#family-and-retirement-migration) follow the rent estimate. Fixed comparison runs retain the earlier participation override and worker-only exits. Resident cuts from edits preserve shares. Added residents blend in the current-year profile.
- Two annual projections use the existing fertility and survival schedules. Rates outside 1860–2060 use the nearest endpoint. Developing turns apply [births and deaths](development.md#births-and-deaths) to headcounts and age composition before departures. The original fixed-population controls retain the distribution alone. Absent schedules leave the projection unavailable.
- The family estimates depend on age, period and the average adult birth cohort. They describe potential households before [age-based sharing and group budgeting](housing.md). One family can split into two households with a single set of dependants. Couples without dependent children, solo adults and retired couples and singles are represented. Ages below 18 are dependants and ages 65+ are classified as retired for this estimate. A block with no adult carers records unsupported youth. These group estimates do not track named partners, lifetime parenthood or shared custody.
- For an early-to-modern transition, interpolate linearly from 1860 to 2020 with endpoint clamping. Children per family decline from 3.2 to 1.75 and the partnered share of other adults from 68% to 44% according to the average adult birth year plus 28. The share of parent pairs living apart rises from 4% to 23% according to calendar year. 55% of retirees live as pairs. These are scenario inputs for testing. There is no claim of historical calibration.

## 7B · Employment

The five levels are Unskilled, Low skill, Medium, High and Very high. A level denotes a general minimum, with no occupational licensing. Default qualification weights use adult cohort timing at age 22. Job weights depend on the sector and current year. See [Qualifications.cs](../../src/Model/Qualifications.cs) for the early and modern distributions. A legacy block with nonzero binary shares uses the lowest and highest endpoints so that its two groups retain their eligibility ordering. Two zero shares select automatic estimates.

1. For each home, find the lowest requirement anywhere, on any legal round trip and on any possibly feasible round trip. A worker below every existing requirement stays unmatched. Only groups with compatible jobs and proof that all are over the 5,400-second daily limit or unreachable leave. Unknown costs, competition and queues never justify an exit. Preserve the remaining participation and skill shares for subsequent turns.
2. Process minimum requirements from highest to lowest. Pool all remaining eligible residents at a home. Split offers by office and ordinary sector within that requirement. Split ordinary hires between retail and other jobs in proportion to their available positions at that level. All levels spend the same remaining road and signal capacity in shared modes.
3. Apportion successful hires and payroll back to the eligible groups at each home in proportion to workers still available. Merge all matches for the same home and workplace before loading the planning estimate. The fixed number of skill passes reuses the same travel costs. No separate route search per household group is needed.
4. The requirement of the job actually filled determines pay, even for an overqualified worker. Base wages are 65, 80, 100, 135 and 190. Office wages multiply this by the existing [office pay factor](markets.md). Within a qualification pass, only the office premium varies across destinations. A workplace's unfilled jobs contribute no earnings.

Priority for scarce qualifications can also give those jobs first use of scarce road capacity. This is a gameplay approximation. Observe outcomes by starting skill as well as overall hiring. The single-group experiment cannot be used to measure changes in the multi-group economy.

The city summary reports a qualification bottleneck whenever it raises the minimum number of vacancies above the simple worker shortage. For each level, compare all jobs requiring at least that level with all workers reaching it. The largest positive difference is a lower bound with the current population, even if all travel were instant. Adding the differences together would count the same jobs repeatedly. This calculation cannot identify which specific workplaces will lose hires.

## Income and class

All amounts are indexes, with one filled medium base job worth 100. Total labour equals the payroll credited to employed residents. For the census, each local worker group shares its actual payroll across the entire group, including those without a job, to estimate the group's mean. Capital and transfer flows are exogenous, independent of any household balance sheet. They do not spend a second copy of office profits or fund shopping.

- The scenario assigns 0.5, 1, 2.5, 8 and 42 capital income points per participating worker by skill and 12 per retiree. Transfer assumptions rise from 4 to 46 per retiree and from 2 to 12 per non-employed working-age adult over the same period. In fixed comparisons, participation overrides in excess of estimated working-age adults pool workforce income over the available adult slots.
- Persistent income for a continuing adult group is 60% of its prior estimate plus 40% of its current rate. New groups start with their current rate. This update runs once after the final price check. Repeated previews and hiring rounds cannot accumulate income.
- Households pool adult rates. Partners are sampled independently from the local mix. Divide permanent income by the square root of household size and compare with an external benchmark of 80 index points. The five bands use thresholds of 40%, 75%, 150% and 300% of that benchmark. Citywide class counts are sums of household counts. These labels describe income, without implying asset ownership.
- The [household budget](housing.md) uses these group means for permanent income and splits hired and unmatched adults for current cash. Its limits inform [local rent bids](rents.md). Savings, ownership, actual housing expenses, relocation and sorting of partners by education remain open.

## Storage and validation

Optional fields extend existing format 2 placements. Earlier saves without cohort or income history initialize on the first ordinary preview. Projection and income history enter the document only on commit. A stale snapshot cannot commit. Template capacity, desired households, actual occupancy, workers and jobs remain separate quantities.

[GP-060, GP-061 and GP-062](validation/scenarios.json) cover cohort persistence, income response, five-level matching, minimum travel costs, sector capacity, bounded queuing and metropolitan cost. GP-027 empirical validation remains open.

### GP-062 · Distributed city

The [two recorded runs](validation/household-results.json) used the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, Windows, .NET 8 Release, one sequential model worker and a cold start in each process. The 2020 fixture has 2,000 placements, 10 million residents and 5 million positions, including 4.64 million office positions. Each run uses fixed work routes, bounded queues, five hiring rounds, 144 ten-minute bins compressed to 19 pricing periods, and a final independent price check. There is no physical propagation step. One sample per implementation includes snapshot creation, solve, census and commit. The input hash, fixture generation, code compilation, disk saves and rendering are excluded. Other processes were not controlled.

- SHA-256 of year, planning sites, settings and sector stocks is `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6`.
- SHA-256 of `tools/age-pyramid/src/usSchedules.json` is `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774`.

| Implementation | Snapshot through commit | Cumulative thread allocation | Peak process working set |
| --- | ---: | ---: | ---: |
| First five-level run | 173.22 s | 13.26 GB | 2.57 GB |
| Reused proposal buffers and pre-sized match dictionary | 173.90 s | 9.04 GB | 2.45 GB |

Both observations were within 180 seconds, with little margin. Reuse reduced allocation by 32%. The timings do not establish a speedup. Other layouts and hiring modes remain unmeasured with these demographics.

Both runs filled 3,803,443 jobs. About 1,196,557 workers remained unmatched, with the same number of vacancies and no departures. The separate GP-061 calculation finds 2,816,400 positions requiring high or very high qualifications, against 1,619,843 eligible workers. The difference accounts for the entire vacancy count to rounding. Changing transport alone could improve who gets which job and the cost of the trip, but could not increase total hires at these fixed requirements and skill shares.

**Unsettled.** Of those hired, 99.98% had final expected daily travel below 90 minutes. Only 76.06% of all positions were filled below 90 minutes. Mean daily travel was 16.68 minutes, outside the 55–65 minute review range. Around 633 final hires exceeded the budget after repricing. In the last round, 0.58% of workers changed assignment or status and 2,327 pairs lost eligibility.

The local queues cleared with zero end backlog, a 600-second peak wait and deadline excess below 1e-7 vehicles. The final estimate had no pending offers, about 13 unresolved metering offers, 21,848 deferred gate offers, two spillback risks and less than 1e-7 unmet shopping visits. No loaded vehicle stocks or physical return journeys are measured. External validation remains NOT_MEASURED.

To reproduce the current version, set a writable results folder and run the test below. The test writes `households.json` outside the reference registry.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP 'megablock-households'
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter 'FullyQualifiedName~HouseholdTests.Metropolis'
```
