# Los Angeles employment allocation

14 December 2026 · [Reproduce the benchmark](README.md) · [Earlier computational cost study](complexity.md)

## Which work is needed?

[The turn](../../../src/Model/EmploymentFeedback.cs) builds a free-flow comparison, initializes the market, then runs the economic feedback loop. Only the comparison and the final priced plan appear in [turn history](../../../src/Io/TurnHistory.cs). The player can compare both average commute time and reachable jobs against the free-flow baseline. The free-flow match and its opportunity counts remain intact.

The intermediate assignment on parking-adjusted costs or prior expectations has a narrower purpose. When no block has a previous economy, [Market](../../../src/Model/Market.cs) needs filled positions and available jobs by workplace and qualification to initialize staffed offices and retail. [OpenMarket](../../../src/Model/WorkAccess.cs) still runs the five qualification levels with separate worker and job margins, exchanges and the combined daily budget. It omits sorting and merging the resulting workplace lists, summing commute seconds and constructing another set of catchments. The next priced assignment still computes the reportable quantities.

When any block has a previous economy, the existing market rule uses that history, with zero initial sales and staffing where history is missing. In this case the provisional neutral match can be skipped entirely. Both cases retain the actual opening travel times for business access, reservation wages and subsequent hiring. Previous hires never substitute for a fresh priced assignment.

## Allocation changes

- [AssignmentRows](../../../src/Model/AssignmentRows.cs) stages each first-pass employment proposal in the row that will hold its accepted amount. The row stays provisional until every origin has contributed to demand. This removes a large write and reread of the separate proposal file. Later passes can revisit a slot and still use the existing buffer.
- [TrafficDemand](../../../src/Model/TrafficDemand.cs) computes one acceptance fraction per destination per iteration. Every applicant faces that frozen fraction. Worker debits, slot debits and willingness bookings are still applied in the original order.
- In the free-flow comparison, each neutral tier contains at most one entry per site per home. When a later tier adds no new destinations the prior order determines the entire merged row. This avoids an additional sort. When a new destination does appear, the full original row is sorted to preserve ties.
- [NeutralOffers](../../../src/Model/NeutralOffers.cs) records legal workplaces in a bit set per proposing home. Intersecting it with the vacancies at the start of repair identifies which donors could take a vacancy. A swap consumes a vacancy and fills the vacated job immediately. Since no new opening can appear, the allocator can skip all other donors. Waiting homes keep their original direct-vacancy test. The mask is independent of exponential decay, including when a legal weight underflows to zero. This optimization applies only to neutral hiring. Wage-constrained exchanges still check the individual pay limits.
- [ReservationWages](../../../src/Model/ReservationWages.cs) searches slots by descending gross pay to find each home's maximum attainable net pay. Eligible travel costs are nonnegative. Once a reachable net wage equals or exceeds every remaining gross wage, that search can stop. All eligible slots remain available in the original bidding order.

These changes preserve the inclusive 5,400-second daily work budget. They introduce no nearest-job cap, subsampling, rounding of small hires or replacement solver. Dense demand can still grow quadratically with the number of sites.

## Measurements

The full opening contains 12,726 blocks. Both it and the clipped 253-block district used the developing turn with fractional hiring, spillback, adaptive routes, shopping feedback, paused demography and at most 30 feedback updates. Pricing covers 144 ten-minute bins. The console runner measures snapshot creation through in-memory commit, excluding loading, building, archiving, UI and disk saves. These are single runs in fresh .NET 8.0.34 Release processes. Compilation overlapped part of the audited routing stage. Timing changes on a shared machine are indicative.

### Audited opening

The [earlier run](complexity.md) and the first pass with the new neutral assignment both reached the fifth parking-adjusted tier before cancellation. Both recorded 515,434,402 proposals across 38 passes. The first-pass offer counts, sites and weights were independently checked for the highest tier. The checks found 49,310,687 without parking and 48,198,015 after parking. The free travel matrix hash remained identical through network setup and parking costs. No candidates were removed to obtain a faster measurement.

| Interval or measure | Earlier run | Neutral changes |
|---|---:|---:|
| Free-flow assignment, including audit work | 133.92 s | 143.05 s |
| First to fifth parking-adjusted tier, measured at first-pass offer completion | 87.52 s | 46.61 s |
| Cumulative proposal generation, including row audits | 83.87 s | 84.96 s |
| Cumulative proposal acceptance | 28.16 s | 7.01 s |
| Peak process working set | 7,349 MB | 6,680 MB |
| Cumulative managed allocations | 25,080 MB | 24,642 MB |
| Cancellation took effect | 602.86 s | 600.21 s |

Proposal generation and acceptance overlap the stage timings and should not be added to them. Cancellation interrupted different points within the final tier, so the first-to-fifth interval uses two completed checkpoints. The free-flow stage was slower in this observation. Neither run completed the full turn. The later exchange screening and priced bid changes were added after this measurement.

### Full opening with the final code

The final run used `--ten-minutes` without `--audit-opening`. It completed both neutral employment assignments before the ten-minute cutoff. The earlier audited runs include verification work, so use the new timings as a standalone baseline.

| Stage | Interval | Cumulative |
|---|---:|---:|
| Snapshot, road graph, routing, departure checks and parking | 187.92 s | 187.92 s |
| Free-flow employment and catchments | 40.82 s | 228.74 s |
| Directional work network | 112.03 s | 340.77 s |
| Opening costs and parking-adjusted staffing | 122.97 s | 463.74 s |
| Market setup, interrupted | 136.69 s | 600.43 s |

The free-flow assignment generated 260,996,682 proposals. The parking-adjusted assignment brought the cumulative count to 515,434,402. Across those two stages the probes measured 66.36 seconds generating proposals, 7.31 seconds accepting them, 6.84 seconds for exchanges and 3.59 seconds finalizing allocation rows. Other work includes cost-table preparation, merging tiers, computing catchments and memory management. The full opening reached 634,188,853 proposals by cancellation, including 118,754,451 in market setup. Cumulative managed allocations were 10,030.2 MB and peak working set was 7,020.4 MB.

**The 600-second target remains unmet.** The next measured bottleneck is market initialization. The cold market uses the customer totals from a neutral shopping allocation. Investigate whether it can compute these without retaining and sorting complete customer trip lists. Keep actual priced shopping flows, unserved demand and feedback intact. Priced metropolitan hiring and all feedback prices remain unmeasured, so there is no full-city forecast here. Queue, held, deferred and residual demand, employment and shopping results are unknown for the full map. These are planning estimates, with no physical loading or independent empirical calibration.

### Completed district

The 253-block district completed in 87.68 seconds versus 107.93 seconds in the previous study, about 19% faster. It allocated 5,186.2 MB cumulatively versus 6,797.7 MB, and peaked at 621.3 MB working set versus 637.0 MB. The largest timed interval was still processing road bids and loads (37.20 seconds). The runs were not interleaved or repeated, and the difference includes machine-load variation.

The district reached 2021 after 30 updates and 31 prices, still unsettled. It reproduced 1,148 allocation passes and 39,019,384 proposals, 1.8354653798366481 × 10⁻⁹ estimated vehicles queued and outstanding, zero held, zero residual offers, zero deferred gate demand and 114,029.67519235704 unmet shopping visits. Both highest-tier offer counts were 60,467 and agreed with independent enumeration. The district omits trips and jobs outside its boundary, so its runtime and outcomes cannot be scaled to the metropolitan area.

### Regression scope

The game built with no errors or warnings. All 39 selected tests passed. [EmploymentAllocationTests](../../../tests/EmploymentAllocationTests.cs) compares neutral first-pass allocation with buffered enumeration, including scarcity, disconnection, transfers and a legal alternative whose weight underflows. It checks cold and continuing markets against full intermediate assignments with both managed and mapped prices. It also checks that the highest feasible net wage survives the gross-pay bound. Pay, corridor, historical reporting and storage checks were included.

A local two-turn test of the 25-block reference city compared the final code with revision `5faef4912e85df0528e9818e1d89de64b2d7df0a`. Both ran the active method. The first turn used eight updates and the second used seven with prior prices. The city, growth, hiring, shopping, directed costs, free-flow employment and both opportunity catchments matched exactly on both turns. The [fingerprints](../../../tests/OutcomeFingerprint.cs) exclude elapsed time and the configuration record.

### Reproducibility

The earlier checked run and both new LA runs used city SHA256 `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177` and library SHA256 `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`. The district after clipping had SHA256 `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D`.

Model and IO SHA256 was `a804d28cd860bc70df28a045b84225f708ba19e9c8b8ac80ff487ebaf81d09f6` for the neutral changes and `91a6ef993f549876d904fea679dc9fc9a8579a76a614ea8cfd4ae0b0a9f73d34` for the final model. The script hashes source files before injecting the timing probes. Logs are local under `tools/la-preview/out` as `employment-open.log`, `employment-district.log`, and `employment-full.log`.
