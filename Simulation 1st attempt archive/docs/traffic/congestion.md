# Congestion and job access

> Historical experiment. The standalone tools described here are on `codex/archive-traffic-diagnostics`. See [City simulation](turns.md) for the current interface.

This page covers the fixed-demand comparison. **Preview turn** and **Next turn** use [bounded employment feedback](turns.md) on the same road model.

Use **Traffic simulation → Job access → Calculate access → Estimate congestion**. The first calculation is the free-flow baseline. The second keeps the same working residents, jobs and shortest routes for its estimate. It shows a separate trial rematch using the resulting journey costs. It never writes these choices to the saved city or to the physical weekday.

## Reading the map

- **Road pressure** marks each direction separately. The ring selects the approach with the largest estimated local delay exposure. The colour uses peak demand after upstream metering relative to service at the most consequential resource on that approach. A signal group can be the problem even where the road has spare capacity. Hover for the corresponding time, desired demand, metered offers and service limit in vehicles per hour. This is a potential constraint. Compare the effect of an intervention before deciding it is a useful place to spend money.
- Click a direction and press **Test +50% service**. This hypothetical intervention increases the selected road's capacity or the selected movement group's saturation flow at the existing green split. It changes neither geometry nor the demand table. The comparison shows change in mean time and workers with at least one second of improvement or deterioration on their original trips. A new bottleneck may appear elsewhere. Reset to test another approach.
- Use **From this home** and **To this workplace** for expected return and outward costs. **Job change** shows positions gained or lost within 90 minutes per day. **Time change** compares local means among matched workers, whose composition can change. Initially the comparison is with free flow. During an intervention the comparison is with the original congested estimate.
- Moving jobs in a block view recalculates the free-flow matches and their traffic before estimating new delays. It reuses route policies. This is a land-use experiment with changed demand, distinct from a service test. Actual changes to placed blocks, population capacity, job capacity or traffic settings invalidate the snapshot. There is still no assignment of traffic to separately drawn highways, internal streets or transit lines.

The extra minutes in the city summary use **all original free-flow matches**, including those subsequently priced out. Each worker counts once. The trial rematch uses the combined 5,400 s rule. That change in employment has not yet been fed back into congestion. It is an indication of exposure to difficult commutes, not an equilibrium forecast of job losses. There is one worker group, one road mode for cost estimates and no residential migration.

## Computation

1. Build one shortest-path directed acyclic graph per destination from open boulevards. Keep every tied entry and continuation weighted by shortest suffix counts. Reject unsupported zero-time or overflowing path counts. A return uses its own direction. In the static free-flow baseline the cost from a workplace back home is already present in the opposite row, so no additional reverse search is required.
2. Use the existing shopping allocation, constrained free-flow employment, attendance, mode shares and vehicle occupancy. Same-block and shared-entry journeys do not consume road capacity. Across each destination graph add origin flow before walking downstream. Accumulate exact desired road and turn volumes for four profiles. Left turns and through/right turns share their respective signal group on an approach. No vehicle paths are sampled.
3. For each of 144 ten-minute bins, apply normalized work outward, work return, shopping and shifted shopping return fractions to those four totals. Return demand is exogenous. Hold one green split and set of metered rates over each consecutive run of identical profile fractions. Use the existing intersection service logic with the starting requests plus local carryover, keeping active phases above its numerical threshold. The queue calculation still advances every ten minutes. Custom curves with different rates every bin take longer. A service experiment changes one local cap. Desired turns preserve their relative shares when metered.
4. Starting from desired demand, propagate only new reductions in the amount each road or group can pass in that bin. Distribute them along the compiled turn shares. Stop at an empty frontier or 192 sweeps. An upstream bottleneck can therefore remove the apparent overload on a downstream road. Remaining reductions after the limit are reported as unresolved offers. They are counts at resources and cannot be interpreted as unique lost trips.
5. At each resource independently, take the lesser of local service and initial backlog plus metered offers. Carry the remaining virtual queue to the next bin. Compute the mean wait of uniformly distributed arrivals. For an unfinished signal queue integrate the later green schedule. Extrapolate the last available rate for a residual beyond midnight and flag the result as unsettled. On roads use the larger of queue wait and the existing volume-delay increment evaluated at at most capacity. This avoids applying an unrestricted fourth power to severe overload. Signal delay here is residual congestion, excluding normal within-cycle red time as in the averaged weekday model.
6. Average each resource's extra seconds separately under the two work profiles. Walk the destination graphs in reverse flow order to obtain expected delay for every pair, including unused alternatives. Apply a turn delay only to the appropriate incoming and continuing links. Add the delay to free-flow times including the access connectors. Re-evaluate the catchments and employment once. The service test reuses the geometry, graphs and request totals. No time-indexed block-pair array or physical activity ledger is needed.

## Limits

This is a screening calculation. Within each bin downstream demand is aligned with the departure profile. It does not account for travel time to the next crossing, diverted drivers or finite storage. Backlog drains analytically at each resource. Deferred volume is not rescheduled onto the rest of the network. Where later service is uncertain, particularly under severe overload, the reported minutes are diagnostic only. The sum of excess metered offers above local service is reported separately as deferred gate demand. Draining traffic can move a peak downstream in ways this calculation misses. No calculated throughput, local backlog or time is a physical observation.

Pressure is based on the local sum of estimated wait times weighted by metered offers. A virtual queue above 80% of jam storage on a road or one of its groups flags spillback risk. This is not a map of queue lengths. Long chains of constraints, especially on a narrow corridor between housing and work, can distort estimates in both directions. The estimator can still count delay at multiple resources in the wrong period. Unresolved metering or a virtual backlog remaining at midnight triggers a visible warning. In severe cases use the location, direction and access sensitivity as hypotheses. Do not treat extreme hour estimates, job losses or precise intervention benefits as calibrated predictions.

The production LTM, its frozen demand, return obligations and budgets are unchanged. This feature does not load physical journeys. The city-level independent calibration GP-027 stays unmeasured.

## Reproduction

Run the normal Release suite first. Then run one benchmark process at a time in a separate PowerShell session.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/congestion-' + [guid]::NewGuid().ToString('N')
foreach ($row in 'SavedCity', 'Metropolis') {
    & 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~CongestionTests.$row"
    if ($LASTEXITCODE) { throw 'Congestion benchmark failed' }
}
Get-Content "$env:MEGABLOCK_RESULTS\*.json"
```

[GP-032 and GP-036](validation/scenarios.json) separate fixed-demand evidence from later behavioural feedback. The fast tests cover zero demand, a narrower pulse, shopping overlap, asymmetric access near the limit, closures, equal alternatives, a shared signal, upstream metering, a late unfinished pulse and a job relocation. The one-hour 3,600-vehicle pulse on a 384 m road has a mean queue delay of 1,800 s at 1,800 veh/h and 600 s at 2,700 veh/h. This agrees with independent LTM10 queue integrals over 14 bins including drain. Both runs finish all offers. This checks only one outward path under constant service. There is no matched metropolitan OD reference.

## Local measurements on 12 December 2026

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8` with the planning changes, Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. Single sequential model worker. Each process warms a tiny two-site case before timing. The 2,000-block cases run in GP-035 order. Cold time includes free-flow planning, route compilation, demand aggregation, metering, all-pair costs and the trial employment allocation. Cached time is a +50% service test at the highest exposure, including recomputing profiles, all-pair costs and allocation. Input loading, generation, hashing, UI and executable build are excluded. There are 19 distinct consecutive profile periods in these 144-bin samples.

| First sample | 386-block save | Distributed | Eastern |
|---|---:|---:|---:|
| Cold seconds | 1.45 | 24.72 | 18.31 |
| Compile route policies | 0.59 | 7.02 | 8.48 |
| Aggregate demand | 0.05 | 2.39 | 1.72 |
| Profiles | 0.26 | 1.94 | 2.16 |
| Directional cost sweep | 0.04 | 1.52 | 1.48 |
| Trial allocation | 0.07 | 1.18 | 0.75 |
| Cached test seconds | 0.26 | 4.69 | 4.40 |
| Cold managed allocation, MB | 65 | 2,096 | 1,684 |
| Original workers above budget | 261,684 | 3,327,706 | 4,382,311 |
| Overloaded resources | 672 | 11,558 | 10,605 |
| Approaches at spillback risk | 222 | 4,980 | 5,160 |
| Deferred gate offers | 433,833 | 2,455,393 | 3,812,772 |
| Remaining virtual backlog | 143,895 | 16,565 | 47,948 |
| Unresolved offers at sweep cap | 494 | 1,046 | 463 |
| Unmet shopping visits | 0 | 0 | 0 |

The saved city was measured once. Three sequential benchmark processes each ran both metropolitan layouts with the same input hashes. The highest-exposure approach, over-budget count and unresolved offers repeated exactly within each layout.

| 2,000 blocks, 10 million residents | Cold seconds, median (range) | Cached test seconds, median (range) |
|---|---:|---:|
| Distributed | 32.60 (24.72–53.93) | 4.69 (4.59–7.05) |
| Eastern | 18.31 (15.16–26.55) | 4.40 (4.34–6.07) |

All six cold calculations finished within 60 seconds. The slowest left about six seconds for any other work. These measurements do not establish a one-minute bound for a full turn with repeated demand updates.

Managed allocation is cumulative on the calling thread. Peak process working set across both synthetic cases including previews was 1.26 GB in this sample. The estimator stores compact route choices and two directional cost tables per layout instead of a time series for every pair.

**All three cases are unsettled.** Worker-weighted extra seconds out/back were 10,635/39,204 in the 386-block save, 2,512/5,200 distributed and 10,662/16,953 eastern. These are severe stress signals. They are not credible point estimates of household travel time. The 386-block save placed 262,156 workers at free flow. Only 5,826 are placed in the trial rematch, which would radically change demand. Acting on that number as a settled employment forecast would be unsafe. For the two synthetic layouts, mean reachable positions across residential sites fell from 4,353,400 to 745,525 and 414,130. Trial unmatched workers were 4,456 and 2,218,368, with iteration residuals below 0.004 workers. No physical arrivals or parking stocks are implied.

Testing the highest local exposure in the distributed layout changed mean added time by −3.35 seconds. Approximately 216,446 workers gained at least one second and 1,353,711 lost at least one second. About 568 more workers crossed the budget on balance. In the eastern layout mean added time fell by 12.32 seconds and about 275 fewer workers exceeded the budget. The interventions are diagnostics. Local exposure alone does not establish a beneficial investment.

Earlier single samples at 12 and 64 metering sweeps left respectively 386,297 and 30,479 unresolved offers in the distributed layout. At 192 sweeps with signals updated every bin and time-varying service for backlog the cold runs took 46.7 and 57.0 s, and cached tests 18.2 and 23.7 s. Holding greens over equal profiles changed model outputs as well as time. In the distributed layout the above-budget count moved from 3,366,571 to 3,327,706 and the top approach changed. This sensitivity, outstanding queues and lack of comparable independent observations preclude treating the ranking as validated. Keep the tool for planning comparisons and leave automatic economic feedback off.

Inputs are SHA-256 hashes of the serialized parcels and settings. The 386-block working save is local evidence and may change independently. It is not the frozen LTM fixture.

- Saved city `00025F2750A7AD6FB631B51F31F522D4F81C221E5D2F8A396738A060FF8DC12F`
- Distributed `0154B1AB2AC947ECC0ED87A8565426D3A68DA511ED55C342AFBCAB5F93B005A2`
- Eastern `6CF07E4BEF86990269D0EC4293460D9F4749CBE70FB69111F0EC20D2221C2EC9`
