# City growth and zoned development (7F–7G)

## Try a new district

1. On **Map**, leave **Zone for growth** selected. Choose a residential block made with a saved residential zone design and place it next to an office, industrial or mixed block with a legal return path. Use **Fit blocks** to frame the placements. A standalone residential district needs accessible jobs or demand from existing households. Retail space needs customers.
2. Open **City simulation → Preview turn → Growth**. Compare **Built share**, **Homes ±**, **Residents ±** and **Jobs ±**. Select a block for arrivals, internal moves, departures and the before/after population and positions. The forecast does not edit the city.
3. Choose **Next turn**. Two years pass. The newly built share appears in full colour on the map. The faded portion is remaining zoning. The fill line is schematic. On mixed blocks it averages housing and workplace completion. Roads and template geometry stay fixed. Hover a block to see its current population and positions. The left selector shows the built share and the previous turn's changes, including after reload.
4. Advance again. The labour market, shopping and traffic now see the changed city. New jobs can still be vacant, new residents can be unmatched and recurring commute choices must still satisfy the 5,400-second round-trip rule.

Existing cities keep their saved stock. **Place fully built** fills the available dwellings with the selected year's reference household mix. Stamping the same design in the same place preserves the existing copy. To give an existing district room to grow, add adjacent blocks, expand a design or use the manual stock controls in City simulation. Lowering occupancy or replacing a block edits the scenario and can remove residents.

The unit of development is a top-level placed block, including zones inherited from its nested templates. The separate legacy freehand city-zone rectangles have no planning site in the transport graph. They do not generate people or jobs. Residential geometry without a complete dwelling-size mix is reported as unassessed. Use named residential zone designs to enable housing construction there.

## Timing

The game's normal previews and turns set `evolve: true` on [TurnSnapshot](../../src/Model/BlockStock.cs). The earlier controlled tests retain their original fixed-stock calculation. The averaging test, fixed shopping control and physical weekday do not run development.

The planning estimate prices opening demand and screens the existing free-flow departures. Hiring, spending, rents and the affordability comparison use remaining residents. [DevelopmentPlan](../../src/Model/DevelopmentPlan.cs) then prepares a single bounded change set using those frozen results. Commit verifies the snapshot, applies it once, keeps the preceding economic report with each placement and saves the end stocks and changes in format 2. A cancelled or stale preview cannot commit. Traffic and job totals on the planning report refer to the preceding estimate. No new trip or hire is credited as a consequence of opening capacity.

## Births and deaths

Ordinary turns first apply the [web app's annual schedules](../../tools/age-pyramid/src/usSchedules.json) to each block's own age and sex distribution. A 2020 turn uses the rates for 2020 and 2021 and closes in 2022. The [web app](../../tools/age-pyramid/src/simulate.ts) and game use the same US scenario, including reconstructed early rates and projections. Years outside 1860–2060 reuse the nearest endpoint. The data are model estimates, with no city-specific calibration.

- Each year, sum births to women aged 15–49 at their age-specific fertility rates, allowing half a year's exposure for women who die. Assign 51.2% of births to boys. Apply the annual death probabilities by sex and age, including newborns and the open-ended 100+ group. Age survivors before the second step. Never round people between steps.
- Apply the resulting headcount and age distribution before the employment and shopping estimates. Hold participation per working-age adult constant over the projection, capped at 100%. Babies add no immediate labour supply. Only survivors can depart. End-of-turn arrivals start their first exposure on the next turn.
- The city closes with opening residents plus births minus deaths plus arrivals minus departures. A block also adds inbound moves and subtracts outbound moves. **Growth → Residents ±** includes all of these flows. The map summary and Growth details show gross births and deaths over both years. Older saves have no retroactive events.
- Children live with a family and add no separate unit requirement. Natural change affects household composition. Existing residents can share dwellings when the household count exceeds built units. Record the shortage separately. New arrivals and movers require actual slots, and demolition protects occupied units. Legacy sites without a known dwelling count keep the old headcount overflow measure.

## Family and retirement migration

The map pyramid sums the age and sex profiles of the residents present after commit. The Growth panel reports children who left, retirees who relocated, those still seeking housing, departures and unassessed residents. These are counts of people. Local moves cancel citywide. The earlier census and housing report describe conditions before relocation.

- Age the opening population to the turn's closing year and bound workers by the number aged 18–64. If a fraction of those adults leaves because compatible jobs are demonstrably inaccessible, the same fraction of children under 18 leaves. For example, 30 departures among 60 adults take 10 of 20 children. Each child counts once, including in separated families. This is a statistical estimate without individual family links.
- Add outside arrivals using all 202 age and sex shares of the reference pyramid for the closing year. The existing schedules age the remaining population and normalize its shares. The population count changes only through recorded flows.
- [Retirees](../../src/Model/Retirement.cs) aged 65+ need an affordable dwelling of the appropriate size and a staffed retail site within **30 minutes round trip**, including both directions at their estimated shopping times. A single needs at least a compact home and a couple at least a standard one. Compare the household housing budget with the local asks. A suitable local ask suffices for incumbents, so competition for the same size alone cannot force an exit. Retail access measures the nearest shop with positive service capacity. It does not promise a visit.
- Finalize retirement departures only after both independent and family moves. Everyone aged 65 or 66 is still in their first turn as a retiree. Local moves transfer a proportional share of both old and new retirees, so only the remaining 67+ cohort can leave the city for a second consecutive failure. Return excess independent requests to the waiting counts for singles and partners. The [GP-105 comparison](sharing-years.md) and its mixed-cohort regression exercise this sequence.
- Retirees in [extended families](housing.md) share their family's budget, require a family home and search together with the other adults. All earners need feasible work. A household that loses affordable access first considers the nearest viable travel band, then compares housing and work benefits within the band. Record unresolved relatives separately for the four-year rule.
- For independent seniors, if staying fails, try affordable homes near the previous home before searching farther away. Every origin gets a local pass within ten minutes of mean one-way travel before any origin can claim more distant homes. Within each pass, serve successive five-minute bands nearest first. Use the existing estimated outward and return costs between homes, averaged to approximate proximity. An accessible longer move remains possible even above the work budget. Shopping time determines eligibility separately.
- Within a band split the cohort in proportion to available dwellings of suitable size and price. Check affordability and debit shared available housing, including eligible construction. An independent retiree move transfers only retirees and uses no job or worker. The usual 10% limit on residents moving out of a block still applies. If that limit alone prevents a move to an available home, defer departure. A block without suitable shopping cannot build locally to satisfy retiree demand.
- The Growth panel reports what share of relocating retirees remain within ten minutes of their former home. A block's incoming and outgoing retirees describe the same citywide transfers. Count neither as immigration. The algorithm reuses the turn's travel estimates and one scratch list of candidates. Origins competing within a pass still apply in placement order. No age quota limits the number of retired residents in a district.
- After the first failed search, save the number still seeking a home separately for singles and partners. After a second consecutive failure **four years** have elapsed. Apply the previous waiting shares to the surviving cohort aged 67+, allowing for successful moves. Newly retired residents and new arrivals do not inherit another group's wait. Recovery clears the wait. Missing estimates count as unassessed and break the sequence. Previews never advance the clock. Saves and rewind preserve it. Older saves start with no recorded wait.

## Persistent vacancies

After two consecutive **Next turn** results with surplus housing, the block loses the amount that remained surplus in both. The land stays zoned and can rebuild under the usual construction limits. Residents, jobs and roads stay in place. A fully vacant residential block can return to zero built housing.

In [9D.6](housing.md), eligible family homes can become smaller rentals before demolition. For the remaining stock the provisional rule allows 10% vacancy for turnover. For example, take 100 homes with room for one person each, with no shortage of a particular size. If 45 people live there at both turn ends, 50 homes are flagged on the first turn and removed on the second, leaving five vacant. If instead 72 people live there at the second close, the block keeps 80 homes. Any extra vacancies arising on the second turn start their own wait.

- Measure after local demand, relocations and arrivals. The maximum removable home count is `max(0, built homes − households / 0.90)`. Reduce that amount to protect occupied homes, the local fit by size even where households cannot afford the rent, and housing granted this turn. Each block keeps its design proportions, so a shortage of one size can prevent any reduction. Skip blocks with incomplete housing data or new residential construction.
- Save the remaining surplus in `PendingRemovalCapacity` after subtracting removals. A preview never ages it. Save, reload and **Previous turn** preserve it. Older saves start without a prior observation. Changing the residential design capacity or mix or manually changing built housing starts a fresh observation period.
- **Last turn · Homes** and **Homes ±** show removals in coral, homes at risk next turn in gold and construction in green. Where a block has both removals and new vacancies, the colour shows removals and the details report both. All counts are statistical dwelling equivalents. The rent and housing reports describe the earlier stage before development.

## Relocation

- Each statistical household group retains its household size, minimum size class, current budget limit and counts with and without a fit in the [rent comparison](rents.md). These temporary offers are discarded after the turn.
- Per size, protect the larger of existing occupied equivalents and the local affordable fit. Existing residents with unmet needs can support additional construction on the same site before moves. They are already present and add no population.
- Consider unmet households first. [Phase 8D](joint-choice.md) compares staying, changing jobs locally and moving with retained or new work. Compare income after essential expenses, rent, moving costs, usable area, access to shops and the travel costs of all earners. Use one representative existing job per worker qualification. Limit moves to 10% of the origin's population. A job change at the current home uses no moving allowance.
- Compare all available, affordable size and destination pairs. Try up to eight grants per group in order of net benefit. A move consumes the household's minimum size or a larger substitute at the local ask. Each relocating household takes one dwelling. A moved group cannot move again this turn. [9D.7](vacancy-chains.md) allows one final admission pass on homes freed by local moves and retirement exits. Earlier controls hold them until the following turn.
- Non-retired movers carry the household's workers by qualification and a proportional share of residents under 65. A receiving block combines these with retirees moving in, continuing residents and new entrants. Qualification and population transfers balance citywide. The representation is statistical. It does not preserve individual partners, jobs or exact age and skill combinations of the bidders. The closing census reassesses households from the blended population. Several potential households may share a home.

## Construction and outside demand

The following are provisional game rules. They have no empirical calibration.

- Release at most 20% of the zoned dwellings and each sector's zoned positions per two-year turn. Prefer built space before construction. Expand the housing design proportionally across sizes, only as far as needed to cover granted units. New construction uses the current offer for that size, subject to the [7E minimum rent](rents.md). Jobs open in proportion to the available sector mix. Vacant positions, idle built space and unbuilt capacity are separate.
- [Business viability](business.md) now considers both unserved visits and existing customers willing to switch. Two modelled visits per day can support opening a new retail position. An active position needs 1.5 visits per day to stay supported. Shopping uses its own travel conditions.
- Unmatched local workers support compatible new openings first, after accounting for movers and proposed hires. Use the job site's qualification mix. Newcomers can then respond to existing vacancies, followed by joint proposals for new homes and jobs. These three development comparisons use up to eight nearest potential employers per origin per pass. For local workers process shorter commutes first. For new arrivals compare expected pay and housing benefits after travel costs across addresses with stable index ties. Each eligible amount is spent at most once in its pass. These are development signals. They give no guarantee of employment or future travel time.
- The citywide incoming worker allowance is 4% of the larger of current positions and post-departure workers, with a minimum pool of 100 to let a small city start. Outside groups need an affordable home and reachable position. The city participation rate, capped at the working-age share of the reference pyramid, converts incoming workers to residents. A zero rate admits none. Arrivals bring the projected year’s age distribution and qualifications corresponding to the prospective positions. Estimate their housing allowance using the requirement wage, sector-weighted office premium, attendance expenses, resident goods reserve and the 30% spending cap. No extra capital or transfers are assumed.

### Reusing vacated homes in 9D.7

1. Finalize local moves, retirement exits and ordinary outside admissions. Retain the remaining worker allowance and job stocks. Keep every accepted housing and work claim.
2. For blocks with movers out or retirement departures, project the population after those changes. Read incoming cohorts without mutating them. Recalculate demand with the same sharing response, without advancing rents or income history again. Deaths and worker departures have already reduced the opening census.
3. Compute spare built homes by size, protecting local size needs. Subtract unused units already available in the original market. Limit each release to the original incumbent reservations of its size, and the total to the reduction in reserved demand and the number of people leaving. A block with a continuing housing shortage or missing demand data releases nothing. Check whether blending the projected year's entrant profile at that amount would create a new shortage. When needed, bisect the amount for at most 24 steps.
4. Offer that inventory once, first against unclaimed current positions and then against the remaining supported openings. Use the same price, parking, eligibility, qualification and affordability checks. The eight-employer shortlist is recomputed for the remaining positions. Keep the 5,400-second daily work budget. Neither building more units nor bidding again on the original vacancies is allowed in this pass.
5. A grant replaces an existing reservation. The original slot stays protected from removal and subdivision. Close the final census from the original cohort flows and all entrants. Newcomers receive one-turn job preferences subject to the next employment solve. Jobs a mover vacates stay outside this turn's supply.

The city and block `Chain` records track homes offered and taken, residents admitted, workers and the subset of workers supporting new positions. All arrivals and workers in those records are included in the usual growth totals. The map shows how many newcomers used released homes. Old reports lack this detail. The [controlled study](vacancy-chains.md) compares the new rule with GP-106.

- Exits remain distinct from deaths, moves and external arrivals. Active positions equal starting positions plus openings minus closures. Vacant premises can be reused before removal. This step does not force unmatched workers to leave or load physical journeys.

The bounded candidate lists, representative employer, aggregate sector mix, sequential priority and provisional inputs can all affect which blocks grow. An unsettled plan remains labelled as such. Movement is not proof of convergence or of the benefits of a particular road project.

## Validation

[GP-069 and GP-070](validation/scenarios.json) separate affordability and mobility checks from construction. They cover inactive and vacant capacity, disconnected and asymmetric travel, unmet retail needs, qualification mismatch, supply limits, repeated previews and a multi-turn save and reload. Empirical validation remains NOT_MEASURED under GP-027.

[GP-073](validation/scenarios.json) checks persistent vacancy, recovery before removal, newly vacant capacity, protection by size, rebuilding, preview, reload, rewind and replay in small deterministic cities.

[GP-074](validation/scenarios.json) compares all arrival shares and checks family exits, age limits, a 1,800 versus 1,801 second shopping trip, an unstaffed shop, a rent increase, relocation, construction, recovery, new retirees, reload and rewind. The vacancy fixture uses working-age adults to isolate removals from retiree departures. The commute fixture transfers only the non-retired population.

[GP-075](validation/scenarios.json) compares two-year gross births and deaths per 100,000 opening residents with the sum of two successive frames from the web app's `project(100000)`, rescaled by the starting population of the interval. It checks all 202 closing shares in 1862, 1920, 1962 and 2022, plus isolated cohorts, crowding, workforce, child and retiree departures, save, reload and rewind.

### GP-071 · Distributed city with headroom

The [recorded run](validation/growth-results.json) used the Windows working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, .NET 8 Release and one sequential model worker. It repeated the [GP-068 opening city](rents.md#gp-068--distributed-city) with 25% more zoned capacity and 80% of it built. The 2020 start still has 2,000 blocks, ten million residents, four million occupied homes and five million active positions.

| Input | SHA-256 |
| --- | --- |
| Year, planning sites, settings and active sectors | `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6` |
| Zoned units by size in placement order | `73C53A20768054533B8CA839C09C68CA19965856E39E655E65915484D9088E4E` |
| Age schedule file | `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774` |

- One final cold sample took **93.43 s** from snapshot through commit, including 14.27 s of preparation, five hiring rounds, final review, census and 0.62 s for the development pass after the census. Collecting move bids is included in census time. The prior development prototype took 117.85 s and 1.08 s respectively, before subtracting outbound movers from local labour demand. System load varied. These are individual observations under the 180 s target, with no speedup claim. Final cumulative allocation was 9.09 GB on the executing thread and the process peak working set was 2.37 GB. Fixture generation, input hashes, compilation, test report aggregation, disk save and rendering are excluded.
- End stocks gained 731,536 dwelling equivalents and 294,639 positions. An estimated 295,418 people changed blocks. The external worker cap of 200,000 bound, adding 400,000 residents at 50% participation. Zero workers left. Closing population was 10.4 million. These figures are sensitive to the assumed construction and entry allowances.
- The opening travel hash, employment, budgets and shopping checks matched the previous control. Employment remained **unsettled**. There were 3,803,443 hires and 1,196,557 unmatched workers with as many vacant jobs. The 16.68-minute mean missed the 55–65 minute target. Round trips strictly below 90 minutes covered 99.98% of hires and 76.06% of positions. About 633 workers exceeded the threshold in the final check. No later-turn metropolitan response was measured.
- Fixed routes with bounded planning queues used 144 ten-minute bins compressed to 19 pricing periods. Peak planned wait was 600 s with zero end backlog. There were no pending offers, about 13 unresolved metering offers, 21,848 deferred gate offers, two spillback risks and less than 1e-7 unmet shopping visits. No physical time step, vehicles held or stranded, loaded trips or actual returns were measured.

### GP-071 with family and retirement migration

Two local observations used the same working tree base, input hashes, Release configuration and timing boundaries above. The first implementation took 207.42 s, including 0.97 s for development. After excluding local retiree construction where shops are inaccessible, the final implementation took **130.09 s**, including 23.36 s preparation and **1.13 s** development. The latter excludes age projection and collection of bids. Each version ran once. The variation does not establish a speedup or a reliable 180 s bound. The final sample allocated 9.05 GB cumulatively on the executing thread and peaked at 1.55 GB process working set.

The final turn balanced 400,000 arrivals, zero departures and 295,941 people moving within the city, including 160,438 retirees. No retirees were waiting or unassessed. The city closed at 10.4 million residents, with 724,187 new dwelling equivalents and 294,198 openings. This one-turn workload tests scale. GP-074 exercises the four-year rule separately.

Employment remained **unsettled** after five rounds in both observations. The final review again found 3,803,443 hires, a 16.68-minute mean and about 633 commutes over 90 minutes. With 144 ten-minute bins compressed to 19 periods there was zero analytical service excess, no pending offers or end backlog, about 13 unresolved metering offers, 21,848 deferred offers, two spillback risks and less than 1e-7 unmet shopping visits. No physical journeys, held or stranded vehicles or actual service were measured. The historical reference file is unchanged.

### GP-076 · Metropolitan natural change

GP-071 retains its opening population for the hiring comparison. GP-076 applies the two annual projections before hiring on the same 2020 inputs, revision base, hashes and timing boundaries above. To reproduce it use `HouseholdTests.VitalMetropolis` in the command below and inspect `vitals.json`. Both benchmarks use synthetic cities.

One Windows .NET 8 Release sample on the working tree based on `4150727` took 172.48 s from snapshot through commit, including 14.18 s preparation and 2.59 s post-census development. One sequential model worker allocated 9.04 GB cumulatively, with process peak working set 2.16 GB. Other build activity overlapped this run. One observation does not establish a reliable 180 s bound.

The city had 206,488 births, 236,002 deaths, 400,000 arrivals and no departures. It closed at 10,370,487 residents using unrounded flows. About 294,518 people changed blocks. There was no closing crowding. Employment remained **unsettled** after five rounds. Of five million positions, 3,784,930 were filled. The mean daily commute was 16.77 minutes, 99.98% of hires were strictly below 90 minutes and about 614 exceeded it in the final check.

The queued estimate used 144 ten-minute bins compressed to 19 periods. There were no pending offers, no end backlog or service excess, about 13 unresolved metering offers, 21,875 deferred offers, two spillback risks and less than 1e-7 unmet shopping visits. No physical journeys, held or stranded vehicles or actual service were measured. Empirical validation remains NOT_MEASURED.

To write a new `growth.json` outside the reference registry, run the opt-in test.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP 'megablock-growth'
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter 'FullyQualifiedName~HouseholdTests.GrowthMetropolis'
```
