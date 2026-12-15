# Office and retail markets (6A–6D)

[Business access and viability (9B–9C)](business.md) adds six maps and updates live shopping capacity to two visits per employee. The 20-visit calibration below applies to the historical comparison.

The [7A–7B planning model](households.md) now multiplies qualification-specific base pay by the office pay factor and splits jobs by sector within each requirement. The original experiments below retain their original qualification inputs and wage reference.

Open **City simulation → Preview turn → Business**. Select a layer and point to a block or click to inspect the local results. **Next turn** applies the ordinary preview if its inputs still match, or calculates a new one. The saved block observations inform the next two-year turn. See [development](development.md) for what changes after the estimate.

| Layer | Reading the map |
|---|---|
| Office density | Effective staffed office jobs, discounted for travel. The unit is workers, not jobs per square kilometre. |
| Productivity | Potential output per office worker. White dots on all three office layers mark actual assigned offices. |
| Office pay | Potential daily office pay at the site. Select a residential block for its employed residents' mean across all sectors. |
| Basket price | Price of one representative basket. Lighter colours mean lower prices. |
| Variety | Assortment supported by customers in the district. Grey on either store layer means no staffed capacity. |
| Visits served | Fraction of requested daily visits served for each home. Grey means no visits requested. Inspect a block for the nearest staffed round trip and capacity accessible before competition. |

Economic indexes use 100 as the reference. The colour ranges for site indexes adapt to each map. Compare the numbers between previews. Potential output and wages are visible even on undeveloped sites, but only employed workers receive pay. Retail slots are daily visit capacity, and the same slot may appear in many potential catchments. In the allocation it can be used only once. Unserved visits, unresolved demand and vacancies never earn benefits.

## One turn

1. Apply the [existing departure rule](turns.md). Use the prior committed staffing and visits, capped by current activity, staff and floor. For a city without any economic history, estimate initial staffing with the time-only job allocator and apportion filled positions according to sector supply. Estimate initial customer volumes with a neutral capacity-constrained shopping pass. Otherwise a newly opened establishment starts without sales or staffing history and can still hire and attract shoppers.
2. On the existing boulevard routes calculate economic offers once. Both directions must be accessible. Use the mean of expected work legs as a proxy for meeting travel. Shopping has its own outward and return curves and gate delays from the last final check. Changed networks or incompatible policy inputs restart travel estimates at free flow. Shopping access remains fixed through this turn.
3. Match workers and allocate retail visits. Each of at most three feedback rounds prices demand from current matches and served visits, updates expected work times and repeats both allocations. Freeze pay, prices and assortment. Only staffing and remaining capacity change on the supply side. Check changes in shopping destinations and service status as well as employment. The last **Final check** prices the final demand without rematching. The pressure map still shows the demand entering the last update.
4. Save the per-block results and purpose-specific delays on commit. This extends the optional last observation and expectations in city format 2. A preview or cancelled turn cannot write economic history. The model stores no extra OD-by-time arrays. Shopping costs use a separate pair of scalar matrices on a warm start. The next turn can respond to queues at shopping hours even if commuter traffic has different peaks.

GP-039 retains time-only matching and fixed shopping for comparison. Turn results estimate demand and travel costs. They do not measure vehicle movement.

## Rules and tuning assumptions

All time inputs below are seconds. The parameters in [Market.cs](../../src/Model/Market.cs) are initial gameplay hypotheses. They are uncalibrated at block level. The [UK appraisal research](https://assets.publishing.service.gov.uk/government/uploads/system/uploads/attachment_data/file/706671/agglomeration-elasticities-existing-evidence-and-future-priorities.pdf) informed the productivity exponent, the [OECD review](https://www.oecd.org/en/publications/transport-bridging-divides_55ae1fd8-en/full-report/component-4.html) informed the smaller wage premium, and [Handbury and Weinstein](https://deweinst.github.io/weinstein_website/GoodsPricesAvailability.pdf) motivated separating variety from shelf prices. GP-027 independent validation remains open.

- **6A.** Sum staffed office jobs weighted by `2^(-meanLeg/600)`, including within-block travel. For effective employment D, output per worker is `(1 + D/10000)^0.083` and office pay is `(1 + D/10000)^0.04`. At zero effective employment both are one. Doubling the regularized base raises pay by about 2.8%. Output is a diagnostic. The offer already includes its wage effect.
- **6B.** Take 160 per working day and a time value of 20 per hour in common illustrative units. Within each qualification tier, split mixed sites into office offers and ordinary offers. The remaining places in each offer are weighted by `exp((28800 × (pay − 1) − roundTrip) / (2 × tauWork))`. The time scale in the traffic settings remains a one-way scale. Both actual legs still determine eligibility and a pay premium cannot move the 5,400 s boundary. Keep the existing single exchange attempt. Merge offers for traffic only after allocating and counting office hires and resident premiums. Commercial, industrial, service and other ordinary jobs have equal pay and proportional staffing within a site.
- **6C.** One site represents a single buying group. For prior served visits divided by 10,000, q, the basket price ratio is `1 − 0.03 × (q − 1)/(q + 1)`. The 3% bound is a design choice. Nearby businesses share assortment benefits without pooling purchases. Sum prior customer visits weighted by `2^(-meanShoppingLeg/300)` to get M. Variety is `(1 + M/10000)^0.25`. Repeat visits proxy demand, not unique customers or product counts.
- **6D.** Daily capacity is the smaller of 20 visits per filled commercial position and 0.5 visits per active square metre. Visits originate from all remaining residents using the existing shopping percentage. A representative basket costs 80 at the reference price. Weight remaining visit slots by `variety × exp((14400 × (1 − price) − shoppingRoundTrip) / (2 × tauShop))`. There is no work-time cutoff for shopping. Proposals share each site's remaining capacity proportionally, then reapply for available slots, up to 48 passes. Both sectors retain small numerical residuals separately. No demand suppression, rents, household budget, multicategory stores, competition pricing or city score is inferred.

The [6E and 6F comparison](fractional-hiring.md) repeats the metropolitan layouts with fractional hiring. All economic offers follow the same rules as here.

## GP-044 through GP-046

[Scenario contracts](validation/scenarios.json) and [round-level results](validation/market-results.json). The fast cases cover a two-way meeting link, a vacant employer, asymmetric eligibility, restricted posts and mixed sites, sales and variety interventions, two homes competing for visits, demand changes, shop-specific congestion delays, history and reload.

The cold benchmark holds ten million residents, 4.64 million office positions, 360,000 commercial positions, 100 retail sites and 2,000 blocks fixed. Only office locations change. One layout distributes offices among 1,000 sites. The others have 200 office sites in either one or four centres. All positions are compatible.

| Layout | Office pay | All pay | Filled jobs | Unmatched | Mean commute | Under 90, filled | Under 90, all | Solve |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Distributed | 120.1 | 118.6 | 5,000,000 | 0 | 40.2 min | 99.02% | 99.02% | 37.0 s |
| One centre | 123.5 | 121.2 | 3,277,005 | 1,722,995 | 98.8 min | 50.54% | 33.13% | 32.4 s |
| Four centres | 121.3 | 119.7 | 4,361,058 | 638,942 | 112.6 min | 46.60% | 40.65% | 49.3 s |

Pay is averaged over filled positions. The final check uses each layout's own demand. Every installed job passed the expected 5,400 s test at selection. All three runs were **unsettled**, with 16.7%, 43.8% and 55.4% of workers changing matches or status in the last round. No distance exits occurred. All finished within the 180 s review target. Only distributed employment achieved the strict under-90 target, and none achieved the 55–65 minute mean. The four-centre case filled more jobs than the single centre but had a longer mean among those placed. Do not rank layouts by wages or by these provisional delays alone.

Each served three million requested visits to numerical precision. Available capacity was 3.60, 3.18 and 3.28 million respectively. Visit-weighted baskets were 98.49, 98.52 and 98.50. Estimated shopping round trips were 26.1, 26.4 and 26.4 minutes at the initial free-flow shopping costs. These layouts hold retail geography fixed. Use GP-045 to isolate shelf price and variety responses.

Final virtual queues had 0, 591 and 5,056 pending gate offers, with 13, 43 and 58 unresolved metering offers. The final check flagged 2,329, 1,136 and 1,504 spillback risks. Deferred offers were 762,181, 1,004,398 and 1,461,327. A journey can encounter multiple resources. The estimator omits physical spillback, held vehicles and stranded journeys. Independent empirical validation is NOT_MEASURED.

### Local saved-city check

The separate `TurnTests.SavedCity` case made two successive calculations on a scratch copy of the active 208-block map. It reduced the first residential site's occupancy to 95% for the second calculation. Snapshot through solve took 1.35 s cold and 0.71 s warm. Including commit and a scratch save took 1.79 s and 0.99 s, with 116 and 60 MB allocated on the calling thread. Both used 144 ten-minute bins grouped into 21 periods. Only the second settled. Last-round match changes were 3.23% and 0.38%, with no unmatched workers, virtual backlog or material unserved shopping demand. The last matching passes flagged 39 and 45 spillback risks. This is one local sample per start. Map contents and economic history are local only. The parcel and settings hashes match the saved-city pair in [the earlier timing table](turns.md). Those hashes exclude sectors and history, so they cannot reproduce this check independently.

### Reproduce

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8`, Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. One sequential sample per layout after a tiny warmup. Each fresh solve includes graph construction and route compilation, economic initialization, 144 ten-minute bins grouped into 19 periods, three cost and matching rounds and the final diagnostic. Excludes generation, input hashing, app startup, executable compilation, rendering, commit, save and the physical weekday. Thread allocations were 2.57, 1.80 and 1.80 GB. Process peak across cases was 1.42 GB. Machine load and compilation can affect timing. The recorded run preceded a stock consistency assertion, on-selection retail reach queries and a change to discard the unused planning trip dictionary earlier. Input hashes in the JSON cover parcels, active sector counts and settings, excluding random placement IDs. The source fixture regenerates the inputs without a save file.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/market-' + [guid]::NewGuid().ToString('N')
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.Metropolis
```
