# GP-168 - Should employment use a coarser grid?

## Scope

Read-only feasibility study on the Los Angeles 2019 save. A benchmark observer exports the live developing quadtree turn's cold opening. Fractional hiring, spillback, adaptive routes, shopping feedback, the 64-offer target and completion, and simultaneous road grants remain in effect. The observer stops after the opening market and before feedback or commit. In the game the partial observer is compiled out.

The alternative grids are offline diagnostics on this same snapshot. No alternative hiring model ran. No inference about settled employment, travel after congestion repricing, road capacity after redistribution, housing, sales, queues or a final turn forecast. Independent empirical validation remains open.

## Decision for Los Angeles 2019

Prototype hierarchical grouping for **candidate evaluation only**. Keep the existing simulation areas for wage offers, assignments, vacancies, access checks and road grants. Do not book a hire or a route on a district representative. No gameplay change was made.

There were 16,055,369 feasible active home/workplace pairs in the opening, including unassigned opportunities. The 12,726 placed blocks produced 5,638 adaptive areas. The 1,500-district cut has 311 singletons and a largest district of 26 areas. The requested 1,000-district cut stalled at 1,306 under the local connectivity and distance limits.

### How many groups could replace the original pairs?

The two middle columns split a failed district pair straight back to individual pairs. The last column keeps smaller valid groups inside a failed district pair. A five-minute spread is an exploratory limit on the range of round-trip times within a group, not permission to move the commute cutoff.

| Districts | Preserve eligibility | Also limit spread to 5 min | Nested splits with 5 min limit |
| --- | ---: | ---: | ---: |
| 5,638 original | 16,055,369 | 16,055,369 | 16,055,369 |
| 3,000 | 3,799,984 | 6,196,046 | 4,011,367 |
| 2,000 | 1,990,150 | 9,654,728 | 2,652,653 |
| 1,500 | 1,484,132 | 13,910,927 | 2,469,821 |
| 1,306 | 1,406,994 | 14,655,964 | 2,448,003 |
| 1,500 homes only | 3,854,654 | 6,911,973 | untested |
| 1,500 workplaces only | 3,783,328 | 6,965,575 | untested |

For nested splits, start with the original pairs. At each cut in the reproduction command, try folding workplace groups first and then home groups. Merge a rectangle only when every active member is feasible and the maximum minus minimum daily time fits the limit. Otherwise retain all previous subgroups. Inactive combinations have no weight. An inaccessible or unpriced active pair prevents a merge. The cut sequence and order of the axes matter.

At 1,500 districts this gives **6.50x fewer groups** with a five-minute spread, exceeding the threefold screening target. A two-minute spread gives 6,733,358 groups (2.38x), below target. With eligibility alone, nested splits give 1,027,056 groups. Going below 1,500 saves under 1% at five minutes. These figures assume perfect knowledge of fine costs. The offline calculation examines all pairs. There is no measured speedup yet.

### Why a representative is unsafe

| Representative used for | Invented access | Excluded access | Flips near budget | Existing hires incorrectly excluded | Mean absolute daily error |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1,500 homes only | 0.84% | 0.63% | 11.05% | 9,458 | 72 s |
| 1,500 workplaces only | 0.63% | 0.62% | 9.42% | 12,169 | 61 s |
| 1,500 on both sides | 1.20% | 0.98% | 16.15% | 18,108 | 104 s |

All 4,443,950 opening hires passed the original daily limit and had comparable representative times. With both sides grouped, 206,689 hires have an absolute daily error above five minutes. The mean absolute errors on the outward and return legs are 52 s each. The 95th percentile of absolute net catchment error is 6.44% at homes and 5.46% at workplaces. Citywide net gains and losses conceal local changes.

Proportional redistribution after pooling both sides at 1,500 districts would put 21,694 worker equivalents above budget, with zero unpriced, even using the correct hired and filled totals at every original site. It moves at least 65.51% of the assigned mass between pairs. The 12,388,485 positive opening pairs pool to 771,605, then expand to **16,144,689** positive pairs. Such a redistribution could increase the workload for detailed road grants. This is a counterfactual on frozen assignments, not a result of a coarse hiring run.

### Timing and next experiment

One cold Release run on .NET 8.0.34 x64, with 144 bins of 600 s, 47,962 graph nodes and 122,490 directed links. The opening market checkpoint took 460.2 s from the start of the snapshot, including the cost export. The observer stopped at 462.3 s including assignment export. Compilation, 11.7 s of input loading, offline Python analysis, feedback rounds, final review and save publication are outside this time. Peak process working set was 6,943 MB and cumulative managed allocation was 27,953 MB. This single instrumented run is not a timing baseline for a full turn.

The profile recorded 226,152,640 work offers, 61,607,991 shopping offers and 36,250,275 refill requests. The labour market took 173.6 s inclusive, trade and shopping 154.8 s and route compilation 73.5 s. These counts include repeated operations. One site pair can contribute to multiple skill levels, slots, auctions and refills. A 6.50x reduction in candidate groups cannot be applied to these counts or to total runtime. The opening still had 170,313 unmatched and 3,712,517 residual workers and 1,816,790 vacant positions. No congestion repricing, queue outcome or convergence result was observed.

The next useful test is to time constructing bounds and reusing them across current wage auctions, expanding individual candidates before bidding and checking detailed eligibility and road capacity. Rebuild invalid bounds after repricing. Compare against the same live turn, including total time, offers, refills, assigned workers, access near the budget and the bridge intervention. Check the large trade and shopping time separately in a run without exports before projecting a whole-turn gain.

Working tree based on `a40efef` with local changes. SHA-256 digests from the benchmark follow.

- Model and Io sources `a18d0ac4b2a4fa84855938ab048d96b0a2ff50fcb60f3bd36cbed47f69b308d2`
- City `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`
- Library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`

## Method

1. Keep all existing simulation areas intact. Merge the closest pair of groups by their slowest free-flow direction across members, breaking ties by size and stable ID. Require every pair of members to be within 600 s in both directions and at most four block widths apart between centres. Never bridge a missing road. Stop at each target or when no legal merge remains. This is a separate employment geography. The road graph, editable blocks, population and other simulation grids stay fixed.
2. Select an actual member that minimizes summed round-trip time to the others, weighted by workers and jobs after parking shares. Check the effect of replacing home and workplace endpoints together or just one side. Never use these representative estimates to grant access.
3. Compare every member pair at the actual opening outward and return costs including parking. The inclusive daily work budget is 5,400 s. Weight opportunity changes by available workers times available jobs times skill compatibility. Invented and excluded shares divide by the original compatible feasible mass. Catchment errors are absolute percentage differences after gains and losses cancel within each catchment, for sites with positive baseline access. Weight their percentiles by available workers or jobs. The boundary band includes reachable trips within 300 s either side of the budget.
4. Count active, feasible home/workplace site pairs before wage, sector and vacancy competition. A district pair with any feasible members is one optimistic unit. For a safer count, split every mixed district pair back into its original feasible pairs. Count one unit only when all active members agree on feasibility. A tighter variant also splits feasible groups whose daily costs span more than 300 s. The threefold reduction threshold is a screening target. These counts omit the cost of certifying groups, skill and pay checks, sampling, member resolution and road grants.
5. On the existing opening hires, measure absolute travel errors by leg and daily, weighted by assigned workers. Separately pool the original home/workplace flows, then spread each pooled amount using the original share of hires at each home and the original share of filled jobs at each workplace in that group. This deliberately gives redistribution the correct fine margins. Assert both margins within 1e-7 absolute plus 1e-10 relative. Count ineligible demand before any repair. Half the sum of absolute changes measures the minimum mass moved between home/workplace pairs. It does not identify individual workers. No wage, tier, sector or road feasibility is implied by preserving these margins.

## Reproduce

From the repository root with .NET 8, Python and NumPy, run the following separately. Copy the directory printed after `Labour grid output` into both analysis commands. The first command works on a copy, writes about 763 MB of fine travel data plus 198 MB of opening assignments to the ignored preview output folder and uses the existing memory guard. A stopped export with only `areas.json` and `travel.bin` supports `--access-only`. The latter cannot measure assigned flows.

```powershell
python tools/la-preview/benchmark/run.py --labour-grid --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/labour_grid.py "tools/la-preview/out/labour-grid/metro-<run>"
python tools/la-preview/benchmark/labour_grid.py "tools/la-preview/out/labour-grid/metro-<run>" --hierarchy --targets 5000 4000 3500 3000 2500 2000 1750 1500 1000
python tools/la-preview/benchmark/test_labour_grid.py
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~LabourGridTests|FullyQualifiedName~TrafficRegistryTests|FullyQualifiedName~MarketStageTests"
```

The Python checks cover the inclusive ten-minute merge boundary, a directionally inaccessible neighbour, a 5,400 s vs 5,401 s commute, nonexistent opportunities and redistribution across an invalid pair. The C# bridge test checks the recorded opening against the actual road connection, worker supply, positions and commute eligibility.
