# Employment feedback and block history

## Phase 8E · Economic stability

**Fractional + spillback + adaptive routes** checks [city and neighbourhood outcomes](economic-stability.md) across the latest five rounds. Open **Travel & housing** to see each range, local coverage and the independent travel check. Assignment changes and route switching are diagnostic. The cap remains 30 rounds. Other methods keep their current rules.

## Phase 8D · Joint employment and residential choice

Developing turns compare job changes at home with moves that keep or change employers. Each commuting hour costs 35% of hourly pay per earner. [Joint choice](joint-choice.md) describes the one-month moving expense, the next turn's hiring priority and the limits of the statistical estimates. **Travel & housing report** separates proposed switches from matches in the next calculation.

## Phase 8C · Housing choice and land value

Choose **Housing → Land value** after a preview or open a saved result. [Housing choice](home-choice.md) explains the rent estimates, the incentive to move for more space, lower rent or better shopping, and the occupied residential rent per square metre at turn end. The mean commute review band is 40–75 minutes inclusive. The job limit remains 90 minutes per workday.

## Phase 8B · Parking and door-to-door costs

Set **Parking per household** or **Parking per job** in the zone editor. Both default to one, including for older designs. Commercial buildings add one space per 50 m² of gross floor by default. Change **Floor area per space** to adjust that allowance, or enter zero to switch off the area contribution. A 1,000 m² shop with 30 jobs contributes 20 spaces from floor area plus 30 from employment. Compute gross floor from lot area times building coverage times floors. Job density remains independent of the area allowance.

Block templates sum complete five-metre bays on every parking lane along the uninterrupted road sections, using the junction cuts from the road drawing. Child templates contribute their full inventory. Zone contributions are fractional across a block and follow the built share of dwellings and each job sector. Vacancies do not demolish stalls. Curbs remain available in empty zoning. Older buildings without a residential design use 2.5 residents per household. Saved reports retain their estimates. New checkpoints also capture the road designs needed to reconstruct the supply on rewind.

In **City simulation → Access**, use **Day parking** for workplaces and shops or **Home parking** for residents. The colours show the fraction of spaces reserved at the host block. Purple flags a destination with unmet requests. Select a block for supply sources, overflow, unserved requests and mean time per successful driver. **Travel & housing report** shows worker-weighted contributions over the full round trip.

### Planning assumptions

* Each turn freezes two separate peak estimates after demographic change and proven departures, before feedback. The same space can serve a worker by day and a resident on return. Estimate work demand from active positions by day and available workers at home, using attendance, mode share and passengers per vehicle. Estimate peak customer parking from the busiest moving window of the shopping departure curve over the configured shopping return delay, with at least one ten-minute interval. Distribute potential visits by retail capacity and include returning shoppers at home. Actual appointments and individual car ownership are outside this model.
* Reserve locally first. Neighbours must share a positive-length boundary and be connected both ways. Split scarce spare capacity proportionally across the remaining requests in each connected group. Search outward in centre-to-centre distance, walking through full blocks and preferring less full destinations at equal distance. Only a successful parking block incurs search time. Hosts are debited immediately. Overflow across several blocks is supported. Equally eligible origins use deterministic placement order for choosing hosts.
* Hiring and retail use the covered fractions at each end. Parking-limited positions remain vacant and unserved visits stay unmet. Retail can use residual local space beyond its estimated share. Entirely car-free purposes bypass parking. The statistical model preserves each purpose's fixed mode mix within admitted demand, without a separate reassignment of non-drivers. Reservations are conservative. Unfilled jobs or unused service capacity can leave earmarked stalls idle within a turn.
* A trip across blocks uses 50 seconds of internal circulation at each end, approximating 400 m at 30 km/h. A same-block leg uses one such crossing. Search at the parking block takes 15 + 165 × f⁴ seconds and local walking covers 25 + 275 × f³ metres at 1.4 m/s, where f is the final reserved fraction. Off-site parking adds the connecting distance to the walk and an estimated drive at 30 km/h. The extra drive is outside the boulevard assignment. These are provisional game curves with no empirical calibration.
* Charge parking search once per arrival, and walking and overflow distance on the way to and from the parked car. Expected prices use the purpose's car share. Both work legs count towards the inclusive 5,400-second limit. Parking affects shopping, hiring, adaptive route pricing and the independent final check. No parking failure enters the free-flow departure proof. Old frozen comparisons keep their original access settings and separate price history.

GP-086 exercises these rules under fixed and adaptive planning, including fully denied travel, a remote space beyond the commute budget, home and retail capacity, multiple competing blocks, archive restoration and partial construction.

## Phase 8A · Travel and housing

In **City simulation**, choose **Preview turn**, **Next turn** or **Show saved results**, then **Travel & housing report**. Close it with Escape. GP-085 covers this read-only report. It uses the planning population after ageing and proven departures, before relocation, arrivals and development. The year identifies the resulting turn. All live hiring methods use the same report. Older archives without a report remain readable and show no reconstructed estimates.

The travel report highlights means outside the review range. Hiring, relocation, travel times and convergence are independent of this diagnostic. Compare the mean with employment, potential opportunities, shopping needs, the upper tail and settlement. A short average may reflect the loss of longer commutes through job exclusion. Check the existing hiring rounds and departure figures too.

* **Round trips** use final independently repriced outward and return costs on the assigned paths. Each fractional hire contributes its weight. Unassigned workers have no commute observation. Means and strict shares below 5,400 seconds use unrounded times. Eligibility still includes exactly 5,400 seconds. Percentiles use the first cumulative bin reaching the requested share, rounded to the nearest second, including long trips. Averages over paths within a home and workplace pair hide variation among individual travellers.
* **Travel components** separate local connectors or same-block time from minimum road time for those hires. Detour is extra road running time at free speed. Directional desired volumes on the final paths weight signals and queues at each resource. Red waits count only the increment beyond queue delay. Conversion to person time reverses the vehicle factor once. A missing vehicle factor or a breakdown failing to reconstruct the mean within one microsecond leaves the delay split unknown. Pending and held quantities are estimates. Incomplete queues can truncate delays at midnight.
* **Groups** use each minimum qualification pass's actual remaining worker shares and sparse assignments. The income estimate apportions each home and worker qualification across permanent household income bands using employed members, including second earners. Household partners and individual job destinations are statistical. Unmeasured budgets do not enter the income breakdown. Only the summaries survive the census.
* **Employment** divides assigned hires by the remaining workforce. Jobs in reach averages compatible openings per worker at the matching prices before competition, including unassigned opportunities. The final commute check can disagree with those prices.
* **Daily travel** divides attendance-weighted work time plus served return shopping travel by all remaining residents. Shopping uses its own final delay profiles. Missing nonlocal shopping prices at zero car volume leave the combined estimate unknown. The road cost is a proxy for all travellers. No time is invented for unmet visits. Other purposes and observed physical journeys are outside this model.
* **Housing** shows the mean spending limit among assessed households and mean asking rent weighted by local affordable fits in medium daily wage units. They describe different populations. Actual expenditure is unmeasured. Size classes are under 50, 50 to under 80 and at least 80 square metres. Built inventory with missing sizes is excluded and flagged.
* **History** retains the newest 12 consecutive summaries including the displayed result. Previews append only to a private copy. Committing stores the report with the transition, and rewinding restores the earlier window. Full reports remain available in each corresponding archive. An asterisk marks unsettled results.

## Playing a turn

In **City simulation → Access**, **Jobs in reach** counts compatible jobs reachable from each block. **Worker pool** counts compatible workers who can reach each block. Both use the 90-minute daily round trip before competition for jobs. Each scale runs from zero to the largest count on that layer for the displayed turn. Compare counts across turns because the colors rescale.

On the **Map**, use **Zone for growth** to place an empty block design. The [development pass](development.md) forecasts moves, arrivals and construction at the end of each ordinary turn. Its end stocks become the starting point for the next employment solve. **Fit blocks** frames the city. The left selector shows the built share and last turn's population and job changes.

In **Access → Time change**, select a block to see up to three numbered home-to-work arrows. **Destinations** shows where residents work. **Origins** shows where employees live. Each connection ranks by assigned workers times the extra daily round-trip time over free flow for that same pair. The list shows the delay per worker. Only trips between different blocks with positive estimated delay appear. The map colors compare residents’ mean commutes, which can also change when workers switch jobs. The arrows identify who experiences delay. Use **Road pressure** to investigate possible bottlenecks.

In **Access → Road pressure**, each line shows one direction of the road itself. A small white chevron indicates travel direction. At city scale a coloured dot marks the busier turn group on an approach if its peak reaches 80%. Zoom in to separate busy movements into a bent left arrow and a forked through/right arrow. Zoom closer to see all movements with demand.

Select a line, dot or arrow to compare the road, left turn and through/right group. Each row has its own peak ten-minute interval. Select a row to highlight it. Outside spillback mode, the percentage compares metered demand reaching that part of the network with its estimated service limit during that interval. Above 100%, demand exceeds service. **Highest peak** zooms to the largest such ratio. **Most delay** finds the largest total estimated vehicle-hours of delay. Neither value measures physical road occupancy.

All four hiring options let commuters switch to an alternative route on either leg when congestion makes it worthwhile. The three comparison methods run up to five rounds. [Fractional hiring with spillback](spillback.md) runs up to 30 rounds on the same population, housing and job stocks. The solver can stop early when the estimates settle and the independent commute check passes. The city develops once after the final check. **Show hiring rounds** compares employment, changed assignments and losses at the daily commute limit.

- **Adaptive routes** is a comparison option. Travel times influence job choices without reserving road space for each hire.
- **Queued capacity + adaptive routes** also limits hiring by shared road and signal capacity. It allows up to [ten minutes of planned waiting](work-queues.md) per road or turn. Select a road on the **Work capacity** layer to inspect its planned waits.
- **Spillback + adaptive routes** uses [directional storage](spillback.md) to limit upstream entry when a road fills. Waiting affects the costs used to choose routes and jobs. This experimental option can take longer. On **Road pressure**, the scale shows peak estimated service use. Select a road to see its peak queue, storage and whether the queue restricted entry. The final check reports unfinished queues and requests waiting to enter at midnight.
- **Fractional + spillback + adaptive routes** is the default. It keeps a share of eligible job matches between rounds. Overloaded commutes can trigger smaller trial allocations. Travel costs come from the routes used by the prior assignment. This experiment uses no congestion price penalty. See the [combined trial](spillback.md#fractional-hiring-with-spillback).

The last committed turn sets the selection when a map opens. Older shared or queued methods select the queued option. Other older methods select **Adaptive routes**. Historical reports keep their original methods and results. The [other network methods](network-hiring.md), [fixed-route fractional hiring](fractional-hiring.md), [congestion pricing](congestion-prices.md) and standard hiring remain available for controlled tests.

Use **Save game** in the top right or press **Ctrl+S** to save the current map, turn history, block templates, traffic settings and view. When you close the game, create a map or switch maps with pending edits, choose **Save**, **Discard** or **Cancel**. Discard drops pending block edits as well as city changes. Renaming, creating and deleting maps are explicit catalogue actions. The road and zone editors retain their own design controls.

If another session changes the city, its named copy, the map catalogue, the view files or the shared templates on disk, the game stops the save. Close without saving and reopen to see the other session's changes.

1. Open **City simulation**. Choose **Preview turn** to inspect employment, travel costs, road pressure and growth without advancing the calendar. **Traffic settings** is a separate section. Changing those inputs clears the preview.
2. Select a block in a block layer and scroll below the local summary. Edit the percentages and choose **Apply to this block and preview turn**. This changes that placement and runs a new preview.
3. **Next turn** on either tab accepts an unchanged preview or computes a new one. It advances two years and keeps the opening city and calculation in a temporary session directory until you choose **Save game**. While calculating, **Cancel** leaves the year and employment unchanged. A change to the input prevents the background result from being published.
4. **Previous turn** goes back two years. It restores the city as it stood immediately before pressing **Next turn**, including the edits you had made in that year. Later edits disappear from the active map. Both time controls clear editor undo and redo. You can step back repeatedly. Saved turns remain available after reopening the game. Existing saves start their history on the first new advance.
5. In **City simulation**, choose **Show … results** to inspect the calculation that produced the current year. Rewinding opens that report automatically when available. It describes the earlier population and assignments, before end-of-turn development. If you have changed the layout, the historical report remains in the archive and the panel avoids overlaying it on unrelated blocks. **Preview turn** runs a fresh forecast from the current city.

If Windows temporarily locks a working turn file, the game retries for up to 15 seconds. A failed manual save keeps your session open so you can retry.

The census shows the most recent turn result with its year. An **unsettled** result is provisional. The full turn view reports vacancies, departures, unmatched workers and the estimated commute distribution.

## Looking up a turn for debugging

Give the map name, the years on either side of the turn, and the block number or location. For example, a question about hiring that produced 1990 refers to the 1988 → 1990 archive. Edits made during 1990 appear in the opening of the next archive. Block indices follow placement order within a calculation. Compare stock IDs across years because deleting a placement can renumber later blocks.

Each named map owns `data/maps/<map id>/turns/`. Find the map ID in `data/maps.json`. Read `previousTurn` from its `city.json`, then open `<year>-<digest>.zip`. The digest is the SHA-256 of the entire archive. Follow the link in `opening.json` for the preceding step. [TurnHistory.ReadReport](../../src/Io/TurnHistory.cs) checks the checksum, map, format and years and returns a read-only planning view. The archived view cannot commit or warm a new solve.

| Archive entry | Contents |
| --- | --- |
| `manifest.json` | Format version, map, opening and closing years, UTC save time |
| `opening.json` | Complete city save before the transition, including placement stocks and IDs, previous block reports, expectations, traffic settings and curves, infrastructure, terrain grid, displacement, hydro and zoning |
| `designs.json` | Placed templates, nested templates and their zone definitions. When a shared design differs, rewind imports a new copy to preserve the live library. |
| `outcome.json` | Closing placements and stocks, expectations and turn summary, including hiring rounds, convergence, commute review, departures, growth, wages, shopping, population, qualifications, budgets, housing and rents |
| `planning.json` | Input and screened sites, graph, free-flow and priced catchments and employment, shopping allocations and reach, gate demand and pressure, reservations, prices and projected population. In OD tuples `item1` is the destination index and `item2` is workers or visits. |
| `seconds.bin` | Little-endian Int32 block count N followed by four N × N row-major binary64 tables. In order these hold directed free-flow time, outward work time, return work time and round-trip shopping time, in seconds. Rows represent homes and columns represent destinations. The free-flow return is the transpose. Infinity and NaN retain their meanings. |

Saved history is local to the map and survives normal editing, renaming, switching maps and restarting. Replaying a year creates another archive. The buttons follow the active branch and older branches remain on disk for debugging. On manual save, the most recent city left by **Previous turn** is also copied to `turns/city.json` for recovery of later edits. No automatic pruning is applied. Include the turns directory in backups. Deleting the map deletes its history. The largest entries scale with block pairs and are compressed independently. Neither previews nor cancelled or stale runs advance the chain.

The saved data covers the two-year planning calculation. Separate weekday traffic experiments, renderer state, editor undo history and temporary solver work buffers are outside this calculation. No simulated vehicle or activity credit is reconstructed. GP-072 exercises rewind, branching, saved reports and failure handling.

### GP-072 · Temporary file locks

The Windows regression opens each target for reading without delete sharing. Before the fix the first replacement failed with an access denial. The tests now release each reader after the first failed rename and check the original file contents, a single successful transition, cancellation and edits during the wait.

A separate local Godot 4.7.2 check used a copy of Uniform zoning on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. It replayed the 295-block archive `1986-D605FE914CFE702BE209A7338DF1B47289E115B20F5B20B8558A7FC91F42A82A.zip` from its 1988 closing city. The recovery file was held for two seconds and the active save for ten seconds, starting together. A single Previous turn signal restored 1986. Both city files matched the archived opening SHA-256 `ADE5B6F197928D1FC12BFAA635153284F5FBCEE3C6520756BDA51C3E4A06CEA5`. The recovery file retained the closing SHA-256 `6ED52D1D539C4922CAB6B6D4278F81BB9220981158851CB7EED87F77272FFE02`. This was one functional check with imposed delays, no new traffic solve and no performance or allocation benchmark.

## Who leaves

Before matching, check every worker group against active compatible positions, including filled jobs. A worker leaves if there is at least one such job in the city and every compatible job either lacks a legal road round trip or requires **more than 5,400 seconds even at free flow**. Count the worker as too far if some round trip exists and cut off otherwise. Exactly 90 minutes remains eligible. Missing cost information, no compatible employers, competition, congestion and failure to converge cannot trigger departures. This conservative rule applies to the road network, including connected highways. Revisit it when other modes or housing searches are available.

The preview reports who would leave and estimates traffic for the residents remaining after worker and child departures. **Next turn** applies those exits once. Ordinary developing turns also assess [retiree housing and shopping access](development.md#family-and-retirement-migration) after the estimate. The block records the remaining workforce share and qualification mix. Applying the old citywide worker rate to the smaller population every turn would repeatedly convert non-workers into workers and cause spurious exits. An explicit change to the city participation rate overrides the local share, subject to the working-age limit. Demolition and template downsizing have a separate displacement ledger.

## What changes during the calculation

- The solver freezes footprint, residents, active jobs, shopping demand and settings. It builds the directed boulevard network with [highways and explicit interchanges](highways.md), compiles each shortest-route policy once and reads free-flow times from those same searches. A matching network and policy fingerprint allows reuse of the compiled routes in memory. Previous expected delays are saved per road and movement group for each work direction. They can be used after reloading. The key covers ordered geometry, connectors, capacities, legal directions and settings. Departure percentages are rounded to ten decimal places only for hashing to tolerate floating-point renormalization on load.
- Starting with those expected delays or free flow, allocate workers against available jobs. Each round aggregates employment trips plus shopping visits served under current staffing, estimates pressure and queues over 144 ten-minute bins, reprices all pairs, then rematches. All four modes can shift work trips between a primary route and a congestion-aware alternative in each direction. See [network hiring](network-hiring.md) for delay weights and the additional route stability checks. The fixed-route standard comparison in tests retains its three-round limit.
- Every resulting match must have legal access both ways and an expected door-to-door total at most 5,400 seconds. Check every home and employer balance with tolerance max(1e-7, 1e-10 × stock). Jobs within reach include unchosen opportunities. The [market calculation](markets.md) weights office and ordinary offers by expected pay and total commute time, with capacity constraints and a limited exchange repair. Some unmatched workers can reflect imperfect matching.
- Changed share is the minimum fraction of workers whose destination or employment status changed. Sum the common mass at each home and workplace and the common non-employed mass at each home, then subtract from the workforce. The matched time changes are mean absolute changes weighted by the preceding round's workers in each direction. The potential trip metric covers compatible, free-flow-feasible pairs weighted by workers times compatible positions. This detects changing costs even if everyone initially loses access. Count lost and restored home–work pairs separately from affected workers.
- Stop early when the changed worker and shopping shares are each at most 1%, at most 0.01 visits are numerically unresolved, both the sum of directional absolute changes and the potential mean change are at most 30 seconds, no eligible pair crosses the budget and at most 0.01 workers remain numerically unresolved or exceed the latest unsmoothed budget. Pending queues or metering residuals above 0.01 gate offers still flag the result as unsettled. These are engineering checks. Stability does not establish accuracy.

All methods include [estimated red-light waits and boulevard coordination](signal-timing.md). Select a movement under **Access → Road pressure** to inspect the remaining wait and savings in each direction.

The pressure map reflects the demand **entering** the final round. The employment report uses the **updated** expected costs. The **Final check** prices the final assignments once more with their own work and shopping demand, without further matching. Report the worker-weighted mean daily round trip, share of filled jobs strictly below 90 minutes and that same count divided by all active positions. Exactly 90 minutes counts toward neither the strict under-90 metric nor the over-budget count. No matches means no mean or filled-job rate. The review targets are at least 90% under 90 minutes and a mean of 40–75 minutes inclusive for [phase 8C](home-choice.md). They never lengthen short journeys or relax eligibility.

The [queue approximation](congestion.md) used outside spillback mode omits finite storage, spillback, within-trip rerouting and later downstream arrivals from deferred requests. A virtual gate count can include the same trip at several resources. There are no physical departure, parking, stranded vehicle or return credits in this calculation. GP-027 remains unmeasured.

## What a saved block contains

City format 2 attaches a stable ID and independent stock record to each top-level placement. Nested templates remain design references. Version 1 copies and the **Place fully built** option initialize fully built, occupied and active. Repainting an identical copy preserves its ID and stocks. Opening a legacy map initializes these values in memory and its next save persists them. The template format is unchanged.

- Housing built is a share of the zoned design. Occupancy is a share of the built stock. Dwellings come from lot density, including inherited designs. The closing census counts demographic households separately, even when they share a dwelling. See [housing](housing.md). If any resident capacity lacks a size the dwelling count is unknown. A built vacant home differs from unbuilt capacity. The model can identify a block with occupied homes and no employed residents. It cannot infer the exact count of jobless households within a partially employed block.
- Each copy carries its own projected age shares after the first economic turn. The city pyramid combines local profiles. The [household census](households.md) estimates family composition and indexed current and permanent income. The [housing maps](housing.md) show how much households can set aside, vacancies and how many households could find a suitable home on their block.
- The [rent maps](rents.md) compare that local fit with what households could afford at estimated asking rents. The last saved census supplies prior asks. Only a committed turn advances them. Residents, buildings and cash balances stay unchanged by the rent calculation.
- Built and active positions are stored by office, commercial, industrial, services and other uses. The manual percentages scale all sectors together. Staff and active commercial floor jointly constrain retail capacity. The last observation also holds economic indexes, payroll, staffing and shopping outcomes. The last employment observation retains worker, filled position, vacancy inputs, residual and commute information separately from current stocks.
- Reducing a template caps the affected built and occupied stocks. Increasing the design leaves room for development. The census records residents displaced and active positions removed by downsizing, replacement and demolition. Displaced residents are outside housed demand until a future housing policy handles them. Undo restores those counts along with the copy. Manual population edits directly set the scenario's starting totals. They are separate from displacement and simulation outcomes.
- City simulation and ordinary turns use five levels of qualification. The original two-group tests remain controlled fixtures. Compatible catchments are averaged over the resident or job mix before capacity competition. Identical destinations are combined for travel. The physical weekday keeps its own single-group assignment and arrival ledger.

## Reproduce the checks

GP-037 through GP-040 are in the [validation registry](validation/scenarios.json). Use .NET 8, run the normal Release suite, then run one benchmark process at a time. The saved-city case reads the local open map. Each case saves only to a new scratch directory under the results folder. The synthetic templates supply statistical inputs directly, so their output folders are timing artifacts. Use the history test for actual round-trip save validation.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/turn-' + [guid]::NewGuid().ToString('N')
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~TurnTests.SavedCity|FullyQualifiedName~TurnTests.Metropolis'
Get-ChildItem $env:MEGABLOCK_RESULTS -Recurse -Filter 'run-*.json' | ForEach-Object { Get-Content $_.FullName }
```

## Measurements on 12 December 2026

These historical timings precede the departure screen and additional final check. The raw over-budget counts below used the preceding demand, before final-demand repricing was introduced.

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8`, Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. One sequential model worker. One final cold and one subsequent warm sample per layout. The benchmark initializes a tiny one-site example before the two metropolitan layouts. The first turn uses the GP-036 inputs. For the second, the first residential site's occupancy is set to 95% with no change to the network. The saved city is the local **Uniform zoning** map and can change. All measured scenarios used one worker group.

Elapsed time includes snapshot, initialization, graph, route compilation or reuse, scoring, employment, commit and a scratch ProjectStore save. Input generation, hashing of the benchmark input, loading, executable build, editor rendering, map catalog copying, the physical weekday and later economic features are excluded. Preparation includes the initial match. Allocation is cumulative on the calling thread, in decimal MB. Peak process working set across cases was 975 MB. The saved city had 21 profile periods and the metropolitan layouts had 19. The local queue calculation used 144 bins of 600 seconds with a cap of 192 metering sweeps per profile period.

| Layout | Start | Prep s | Round times s | Total s | Allocated MB | Last change | Unmatched workers |
|---|---|---:|---|---:|---:|---:|---:|
| 208 blocks | Cold | 0.11 | 0.18 / 0.15 / 0.24 | 1.04 | 98 | 1.78% | 0 |
| 208 blocks | Warm | 0.05 | 0.30 | 0.60 | 30 | 0.30% | 0 |
| Distributed | Cold | 9.09 | 5.52 / 4.31 / 5.37 | 24.84 | 1,942 | 16.39% | 0 |
| Distributed | Warm | 6.55 | 6.26 / 5.89 / 4.73 | 23.61 | 1,351 | 9.84% | 0 |
| Eastern | Cold | 9.72 | 5.06 / 4.32 / 4.25 | 23.53 | 1,579 | 33.24% | 1,517,994 |
| Eastern | Warm | 5.24 | 9.73 / 6.64 / 6.41 | 28.17 | 819 | 35.97% | 1,713,802 |

Only the warm 208-block case settled. Every accepted match respected the smoothed daily budget. The unsmoothed figures below expose the remaining risk. Numerical worker residuals were below 0.01 in all six cases. Final virtual backlog and unmet shopping were zero. There is no physical throughput measurement.

| Layout | Start | Lost / regained pairs | New matches over raw limit | Deferred gate offers | Unresolved offers | Spillback risks |
|---|---|---:|---:|---:|---:|---:|
| 208 blocks | Cold | 0 / 0 | 0 | 10,801 | 0.007 | 32 |
| 208 blocks | Warm | 0 / 0 | 0 | 13,595 | 0.009 | 35 |
| Distributed | Cold | 90 / 80,669 | 853 | 671,124 | 158 | 1,189 |
| Distributed | Warm | 27,718 / 20,126 | 177,845 | 1,145,138 | 206 | 3,344 |
| Eastern | Cold | 485 / 26,262 | 22,862 | 511,887 | 155 | 790 |
| Eastern | Warm | 5,613 / 3,989 | 163,051 | 1,452,450 | 192 | 1,893 |

An earlier development sample before the potential-pair convergence check and optional qualification controls took 28.13 / 26.95 seconds distributed and 31.56 / 21.54 seconds eastern. Preparation reached 13.87 seconds in that run. Timing varies, and route reuse does not guarantee a faster second turn. Both sets meet the one-minute planning target locally. Neither shows a stable equilibrium in the stressed metropolis. Keep reported access changes and job losses provisional, especially in the eastern case. Do not use the unsettled share to drive migration. GP-027 independent validation remains open.

SHA-256 of serialized parcels and traffic settings, cold then warm, from local benchmark records under `.godot/turn45-b` (ignored). The archived source of each synthetic layout is `TurnTests.Metropolis`. The two warm hashes also require the preceding cold turn's expectations to reproduce the solve.

| Layout | Cold | Warm |
|---|---|---|
| 208 blocks | `33604FCE65F9CF8CE19372D9E3164D9D045E8054E8019821F1C331A7D39D0FF6` | `C2E36007D6A9226B6C1FBC535FA2E9B65D519CA037B0FD443096DE193D29EA8F` |
| Distributed | `0154B1AB2AC947ECC0ED87A8565426D3A68DA511ED55C342AFBCAB5F93B005A2` | `436442219CAC43140D7B4D6D9FFEE9600F6723A184FADD77CAC6D435D0EBF44C` |
| Eastern | `6CF07E4BEF86990269D0EC4293460D9F4749CBE70FB69111F0EC20D2221C2EC9` | `3E91A3B5D2F306CC00001B9112DE73AD42382E42F798F4802E4F59C62EEF6B6E` |
