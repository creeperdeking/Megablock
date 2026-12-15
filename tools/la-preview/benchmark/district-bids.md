# GP-170 - Bidding on workplace districts

Version 1.9.0 adopted this auction for live turns. [GP-171](live-districts.md) covers the released policy and profiling command. The results below describe the earlier prototype and its contemporary control.

## Los Angeles 2019 results

**Keep the prototype for further feedback tests.** It passed all four opening review targets. The next comparison should track changes in local road demand, employment and the number of commuters crossing the 90-minute budget after repricing. A sparse assignment can move travel between nearby roads even if the opening mean is stable. At this stage the game default was unchanged.

| Opening quantity | Current | District bids |
| --- | ---: | ---: |
| Employment including setup | 209.78 s | 143.41 s |
| Completion auctions | 42.63 s | 32.26 s |
| Retention | 14.85 s | 5.82 s |
| Road refill grants and reload | 51.75 s | 32.92 s |
| Snapshot through employment clearance | 333.74 s | 279.57 s |
| Snapshot through opening market | 489.03 s | 418.43 s |
| Indexed candidate visits | 415,146,613 | 416,267,973 |
| Work proposals including preliminary passes | 226,152,640 | 201,002,498 |
| Pay-accepted slot contracts | 42,260,982 | 24,410,452 |
| Refill requests | 36,250,275 | 19,956,473 |
| Positive home/workplace pairs | 12,388,485 | 8,249,275 |
| Cumulative managed allocations | 27,952.8 MB | 21,806.1 MB |
| Peak process working set | 5,894.9 MB | 6,402.8 MB |

In 15 completion auctions, the prototype combined 44,089,371 of 64,945,016 candidate terms into 11,012,610 grouped weights. After willingness checks the district pass sent 24,828,054 positive bids, including individual bids. It made 24,843,254 individual bookings before additional checks and road cuts. Both runs still needed five road retries. The main gain was smaller assignment rows feeding the later passes. Candidate scans actually increased by 0.27%. The profiler records district proposals and acceptance separately from ordinary work proposals and acceptance. Compare the inclusive completion and employment stages to avoid dropping that cost.

Employment time including setup fell by 31.6%, pay-accepted contracts by 42.2%, refill requests by 44.9% and opening time by 14.4%. Peak working set rose 8.6% despite 22% fewer cumulative managed allocations. One cold run per side limits the timing evidence. Unchanged route compilation took 93.34 s with pooling versus 80.99 s in the control. Trade and shopping took 135.51 s versus 151.86 s. The previous GP-169 control measured 170.27 s for employment and 410.19 s for the opening, with identical baseline employment totals and contract counts. The workload reduction is more reliable than the exact wall-clock percentage.

| Opening outcomes | Current | District bids |
| --- | ---: | ---: |
| Assigned workers | 4,443,950 | 4,444,299 |
| Unmatched workers | 170,313 | 170,313 |
| Residual workers | 3,712,517 | 3,712,169 |
| Vacant jobs | 1,816,790 | 1,816,441 |
| Mean daily commute | 2,247.057 s | 2,247.083 s |

All positive hires passed the individual commute test. Worker and position totals balanced. The citywide gain was 349 worker equivalents (0.008%), with the mean commute increasing by 0.026 s. Sums of absolute changes were 4,397 workers across home totals, 3,603 across workplace totals and 140,675 across individual home/workplace flows. The flow measure counts both ends of a reassignment. The largest absolute home change was 25.36 and the largest workplace change 23.81. Home areas with 10,693 workers and workplaces with 25,650 positions saw their respective hire or fill rates change by over one percentage point. Those counts describe stock in affected areas.

### Run record

The same Release executable ran the prototype first and the control second on .NET 8.0.34 x64. Both used the LA 2019 save, 12,726 blocks, 5,638 adaptive sites, 47,962 graph nodes, 122,490 directed links and 144 daily bins of 600 seconds. The prototype built 1,500 districts. Snapshot times include the cost export, with the assignment export after clearance and before shopping. Compilation and input loading are excluded. Employment includes district setup, priced access and labour clearing. Other stage times overlap. No LA feedback rounds, convergence assessment, final queue estimates, development or publication occurred. Full-turn time and independent calibration remain unmeasured.

The regression suite includes combined and individual demand competing for the same openings, retained pay limits, the daily budget, missing costs, mixed wages and sectors, trial exclusions and deterministic expansion. The wide bridge test exercises grouped bids on a complete live turn at 55 districts. Both control and prototype require zero crossing hires without the missing exit and positive crossing after it opens.

Working tree based on `a40efef` with local changes. SHA-256 digests follow.

- Model and Io sources `6948398746ad0a2fd1be25123a2d03c6a7c91fe9a02b347a616ed62242669380`
- Benchmark DLL `b0afcfe0bc25e5cad13be22042eaa4592c65ea93bde4e9d485dbf1d654f066ff`
- City `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`
- Library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`

## Experiment

[GP-169](hierarchical-work.md) shared a travel weight while continuing to submit individual offers. Here a home can submit **one wage bid for several workplaces**, compete for those openings and receive an aggregate award. Only successful bids need assignment to specific workplaces.

This was an opt-in benchmark and test path on the live developing quadtree turn with fractional hiring, adaptive routes, spillback and shopping feedback. The game has no switch for it. It keeps the original fine travel weights. No GP-169 midpoint approximation runs with this experiment.

### Where pooling occurs

The first auction still samples the live target of 64 offers per home and skill. The follow-up auction reopens all feasible jobs for remaining workers. Pooling replaces **only the first pass of that dense completion auction**. It counts against the same iteration limit. Any remaining workers and jobs continue in the original fine auction. This preserves an opportunity to apply to better-paying slots individually if a group was too restrictive. Previously retained work, priority, existing wage bookings and the initial sampled auction stay in the ledgers.

[DistrictBids.cs](../../../src/Model/DistrictBids.cs) reuses the 1,500-district geometry of [EmploymentDistricts.cs](../../../src/Model/EmploymentDistricts.cs). District membership requires legal directions at free flow, no more than 600 s each way between any two members and at most four block widths between centres. Homes remain individual. A single auction has one qualification tier. Pools further separate workplace district, office status and wage premium.

1. For each vacancy snapshot, build disjoint pools from open slots. Check each potential member using the live masks, wage eligibility, retained-contract exclusions, vacancy threshold and current road restrictions. Use a pooled bid only if every open member is allowed for this home and the original daily commute costs span at most 300 s. Otherwise bid individually. Any missing or over-budget trip remains excluded.
2. Sum the original vacancy-weighted gravity terms, then send just one entry into the existing nested willingness calculation. Use the slot with the smallest willing workforce as a conservative limit. The group does not create workers or relax a wage threshold. It can reduce a home's first-pass request.
3. Freeze all proposals before allocating. At each slot, combine individual demand and the pool's demand apportioned by remaining vacancies. Apply a single capacity ratio to both. The pool's total acceptance is the sum of its accepted slot quotas. This prevents a workplace from promising the same capacity twice.
4. Distribute accepted group quantities against the accepted quotas in deterministic, permuted home order, consuming one slot quota at a time. This produces a sparse assignment and preserves the awarded totals at both ends up to rounding. Each resulting booking debits the original home, slot and pay ledger. Individual exchanges, road checks, rejections, retries, payroll and shopping still use actual sites.
5. The main approximation is the distribution **within** a district. Two nearby workplaces may use different highways or ramps. Sparse assignment changes which home takes which job, can change bottlenecks and may shift who is ultimately hired. The ordering is deterministic but does not estimate an individual preference for a specific member. Passing the pre-grant stock tests does not establish convergence or empirical accuracy.

### Measurement

The [registry entry](../../../docs/traffic/validation/scenarios.json) specifies review targets of 20% fewer pay-accepted slot contracts or refill requests, 10% lower employment time including setup, less than 1% relative change in employment and less than 60 s change in mean daily commute. Candidate terms before pooling, grouped wage inputs, submitted positive proposals, actual bookings, contracts after reservation checks and refill requests are distinct counts. Total work offers also include the large preliminary allocations before the wage market.

### Reproduce the current opening

From version 1.9.0 onward the command with or without `--district-bids` uses pooling. For the historical comparison, use logs already captured from the pre-adoption control. The current opening export requires .NET 8 and Python and writes about 1 GB to an ignored directory.

```powershell
python tools/la-preview/benchmark/run.py --labour-grid --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
```

[compare_districts.py](compare_districts.py) requires identical city and library hashes, area metadata and individual travel tables. It checks every positive assignment for legal travel times and the inclusive 5,400 s daily budget, checks home and job capacities and verifies city totals. Local share changes use all workers or jobs at each original site as denominator.
