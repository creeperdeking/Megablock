# Asking rents and affordability (7E)

Choose **City simulation → Preview turn → Housing**. The rent maps appear with the [housing maps](housing.md). Select a block and scroll down to compare the last committed ask, this turn's asking rent and the target implied by current bids. The weekday index uses 100 for one medium base wage.

| Map | Question |
| --- | --- |
| Asking rent | What would a home cost here? Choose one size to compare similar homes across blocks. The combined view weights rents by built units, including vacant ones. |
| Priced out | Among households with at least one suitable size built locally, which share cannot afford even the cheapest such size? This ignores competition. |
| Affordable fit | What share of all assessed households could find a suitable home within budget if each unit could be used once? This includes competition. |

Grey means the selected quantity is unavailable. A missing size has no ask. Unknown inventory or budgets leave the rent comparison unmeasured. A known vacant building with no local households can still have an asking rent. The last two maps have no denominator there.

See [phase 8C](home-choice.md) for the current turn model. It uses the local target below alongside comparable homes across the city. The following describes the standalone 7E control.

## From spending limits to asking rents

[RentMarket.cs](../../src/Model/RentMarket.cs) runs once per residential placement after the final employment check. Each statistical group contributes its minimum home size, household count, permanent income band and [7C spending limit](housing.md#7c--household-budgets) as a maximum bid. This happens before averaging by band. A hired and an unmatched worker may have different bids even when their permanent income is identical. Bids depend on local earnings, the household mix, essential goods prices and workplace attendance.

1. Process groups in descending bid order. Count each against the smallest adequate built homes first. Only the remaining fraction can compete for larger units. Households that cannot meet a size's minimum ask do not contribute to its price. Unbuilt capacity has no effect.
2. Estimate a target for each size from the bids covering the final 20% of its built supply. Include any unfilled part of that window at the minimum ask. Weight fractional bids by the units they cover. For example, with 100 units, 90 bids of 30 and 10 bids of 10, the last 20 units average 20. With 120 units the window contains four bids of 10 and 20 units at the minimum. Using a window reduces sensitivity to a single marginal group.
3. Cap a smaller home's target at the cheapest larger substitute. A larger home can satisfy a smaller need. A smaller home cannot meet a larger minimum.
4. New sizes start at target. In this original price control a continuing size moves halfway from its last committed ask to the current target. [9D.5](housing.md) uses 35% on developing turns. Cap the resulting ask at that of a larger substitute as well. This cap can accelerate a price reduction when larger homes become available. **Preview turn** repeats the same calculation from the committed census. **Next turn** advances the price once and saves it in the optional format 2 rent report. Earlier saves need no migration.

Minimum asks of **8, 12 and 16** for compact, standard and family units, the 20% window and the half adjustment per two-year turn are provisional gameplay parameters. They have no empirical calibration. Low occupancy affects the number of resident bids relative to built units. Multiplying prices by the vacancy rate again would count that signal twice. These are local estimates of asking rents. No landlord receives money, no household pays rent and no lease or move is committed. A location can benefit from better employment and shopping through its residents' budgets. Potential incoming residents do not bid here yet.

## Affordability and scarcity

In the game, the separate [7F–7G growth pass](development.md) follows this comparison. It can act on the offers once. Historical rents, budgets and employment always refer to the population before those moves and openings.

The bidding pass estimates prices. Its assignments are discarded. A second comparison at those asks distinguishes three effects.

- **Missing size** counts households with no suitable size built at all.
- **Priced out** counts households whose limits fall below every adequate local ask, even before capacity competition. A bid equal to the ask qualifies. The block breakdown shows these counts by permanent income band alongside all households in each band.
- **Affordable fit** counts the maximum households that can simultaneously fit within budget. Each household can use a consecutive range of built sizes from its minimum through the largest it can afford. Process lower budgets first so the tightest upper bounds come first. Take the smallest suitable remaining unit. This keeps larger units available for later households without losing a feasible assignment.

The **extra gap due to rent** is the best fit at any price from 7D minus the affordable fit. It excludes shortages that already existed before considering prices. For example, if five households all want three suitable homes, two must go without. If two cannot afford the rent, three may still fit. The price exclusion count is two, while the additional gap due to price is zero.

Sum these local comparisons across blocks. The identity on assessed blocks is `households = structural gap + extra gap due to rent + affordable fit`. The two gaps measure demand for separate suitable homes. Actual occupancy and vacancies are separate scenario inputs. Neither hypothetical assignment changes the physical traffic ledger, hiring, shopping, population, departures or construction.

The calculation sorts at most 277 statistical groups per block once, then scans at most three sizes per group twice. It creates no new origin–destination searches and retains only aggregate reports.

## Validation

[GP-066 and GP-067](validation/scenarios.json) check supply and bid changes, fractional competition, substitution, unknown stock, class-specific exclusion, the adjustment rule, repeated previews and save/reload. An independent exhaustive assignment check covers 180 small deterministic markets. External calibration remains NOT_MEASURED under GP-027.

### GP-068 · Distributed city

The [recorded run](validation/rent-results.json) used the Windows working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, .NET 8 Release and one sequential model worker. It repeated the [GP-065 fixture](housing.md#gp-065--distributed-city) with 10 million residents, 2,000 blocks, five million jobs and four million fully built and occupied homes. The 2020 start has no prior rents.

| Input | SHA-256 |
| --- | --- |
| Year, planning sites, settings and active sectors | `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6` |
| Zoned units by size in placement order | `0A0F7186ACF6B213589C0E5835FD99B5F0427BBC77EEF42D985264024D753815` |
| Age schedule file | `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774` |

One cold snapshot through commit took **138.42 s**, including 19.09 s of preparation, five hiring rounds, final review, household budgets and rent estimation. Fixed work routes and bounded local queues used 144 ten-minute bins compressed to 19 pricing periods. Allocation was 9.06 GB cumulative on the executing thread and the process peak working set was 1.64 GB. The timer excludes fixture creation, hashing, compilation, test report aggregation, disk save and rendering. Other processes were uncontrolled. The run met the 180 s review target. Timing differences from GP-065 cannot establish a speed change.

- All four million homes were quoted. The mean ask was **20.46** on the weekday base of 100. Of 5,663,138 estimated households, 1,601,562 could not afford any suitable local size before competition. The structural shortage was 1,663,138 homes. Applying the price limits reduced fit by another 46,109 to 3,953,891 households (69.82%).
- The GP-065 hashes, budgets, employment, mean commute, over-budget count and unmet shopping checks passed. There were 3,803,443 hires, 1,196,557 unmatched workers, as many unfilled positions and zero exits. Employment was **unsettled**. The mean round trip was 16.68 minutes, below the 55–65 minute target. About 633 workers exceeded 90 minutes. Strictly shorter commutes covered 99.98% of hires and 76.06% of positions.
- Peak wait in the planning queues was 600 s with zero end backlog. The final estimate had no pending offers, about 13 unresolved metering offers, 21,848 deferred gate offers, two spillback risks and less than 1e-7 unmet shopping visits. No physical time step, vehicles held or stranded, loaded trips or actual returns were measured.

To write a new `rents.json` outside the reference registry, use the opt-in test.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP 'megablock-rents'
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter 'FullyQualifiedName~HouseholdTests.RentMetropolis'
```
