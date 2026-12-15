# GP-169 - Hierarchical employment evaluation

## Scope

This opt-in experiment builds on [the GP-168 geography screen](labour-grid.md). Both sides run the live developing quadtree turn with fractional hiring, spillback, adaptive routes, shopping feedback, the target of 64 offers with completion and the same road allocation. The hierarchy is compiled only into the benchmark and tests. The player build omits the partial hooks. The LA benchmark works on an isolated copy and stops before feedback and city publication.

## Decision

Keep the prototype opt-in. It passed the grouping and citywide outcome checks and missed the time target. The aggregate figures hide local changes. The next performance experiment should reduce the number of individual offers or road requests that need processing, with exact access, pay and capacity checks for any resulting hires.

## Los Angeles 2019 results

One cold run per side, prototype first, then the current policy using the **same Release executable**. Matching input hashes, byte-identical travel tables and area metadata. The 12,726 placed blocks produced 5,638 adaptive sites, 47,962 graph nodes and 122,490 directed links. The 1,500 districts covered 16,055,369 eligible active pairs with 2,469,821 shared exponential factors, exactly matching the earlier screen (6.50x, above the 3x target). The baseline already caches some factors. This ratio describes eligible pairs per group, not a measured reduction in CPU instructions.

| Opening metric | Current | Hierarchical |
| --- | ---: | ---: |
| District setup and priced access | 0.24 s | 2.88 s |
| Work proposals, inside labour market | 64.71 s | 62.50 s |
| Labour market including road clearing | 170.03 s | 219.59 s |
| Employment including setup | 170.27 s | 222.47 s |
| Individual indexed candidate visits | 415,146,613 | 415,034,090 |
| Work offers | 226,152,640 | 226,235,482 |
| Refill requests | 36,250,275 | 36,274,457 |
| Trade and shopping | 135.16 s | 151.86 s |
| Snapshot through opening market | 410.19 s | 539.98 s |
| Cumulative managed allocations | 27,952.5 MB | 28,177.8 MB |
| Peak process working set | 6,692.5 MB | 5,970.7 MB |

Proposal time fell by 2.20 s while setup rose by 2.64 s. The weight rows alone allocated 243.7 MB. Candidate visits fell just 0.027%, work offers rose 0.037% and refill requests rose 0.067%. The current auction still checks individual vacancies, restrictions and wage slots and can reopen unsampled offers. The extra setup is difficult to recover by changing the cost of the gravity function alone.

The measured employment stage was 30.7% slower, missing the 10% improvement target. **Timing is noisy.** Route compilation, upstream of the intervention, took 116.06 s in the prototype run versus 67.84 s in the matched baseline. Road refill grants and reload took 43.93 vs 31.51 s. An earlier baseline taken during development with overlapping build and test activity took 336.85 s for employment and timed out during shopping at 600 s. It is excluded from the paired comparison. The earlier GP-168 run took 173.93 s for employment. These observations do not establish a causal slowdown or a memory saving. The stable workload counts provide stronger evidence against a large speedup.

| Opening outcomes | Current | Hierarchical |
| --- | ---: | ---: |
| Assigned workers | 4,443,950 | 4,431,668 |
| Unmatched workers | 170,313 | 170,920 |
| Residual workers | 3,712,517 | 3,724,193 |
| Vacant jobs | 1,816,790 | 1,829,072 |
| Mean daily commute, assigned workers | 2,247.06 s | 2,249.75 s |
| Positive home/workplace pairs | 12,388,485 | 12,406,077 |

The prototype assigned 12,282 fewer workers (0.28%) and added 2.70 seconds to the mean opening round trip, inside the 1% and 60 s review targets. All positive assignments passed the original inclusive 5,400 s check. Home and workplace stocks and city totals passed. Home areas containing 810,678 workers saw the local share hired move by more than one percentage point. Workplaces containing 803,461 positions saw a corresponding change in the share filled. These are counts of people or positions in affected areas, not counts of individual reassignments.

Measured on .NET 8.0.34 x64, 144 daily bins of 600 seconds. Timings use wall clock, including both benchmark exports in opening time and neither in the employment subtotal. The latter sums employment district construction, priced work access (including hierarchical weights) and labour market stages. Compilation and input loading are excluded. There were no LA feedback rounds, congestion repricing, final census, development or commit. Settled employment, queue outcomes, empirical accuracy and full Next turn runtime remain unmeasured.

Working tree based on `a40efef` with local changes. SHA-256 values for the paired run follow. After measurement the benchmark logging was adjusted to print the employment checkpoint.

- Model and Io sources `3f423638d6e438f0cf978732b26a6d08348c07d5f0b544160bf6d62ab38c99b7`
- City `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`
- Library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`

## Implementation

- [EmploymentDistricts.cs](EmploymentDistricts.cs) uses the current turn's free travel table. Complete linkage requires every pair of members to be within four block widths between centres and within 600 s in **both** directions. The priority queue uses the slowest leg, combined size and stable IDs. Retain the intermediate cuts at 5,000, 4,000, 3,500, 3,000, 2,500, 2,000 and 1,750 before targeting 1,500 districts. If no valid neighbour remains, stop. The benchmark leaves maps at or below target unchanged.
- The active axes omit sites with no available workers or no positions after parking. For each new price snapshot use the actual eligibility bit for every candidate. A group can share a weight only if all active pairs are eligible and their maximum and minimum daily costs differ by at most 300 seconds. Skip wholly ineligible groups. Otherwise split the coarser side, homes first at a tie, reversing the earlier bottom-up study. All current member costs are still read to certify these bounds.
- Evaluate the ordinary exponential once at the midpoint of the daily range. The implied daily cost used for this preference differs from the original by at most 150 s. This bounds the input to the weight only. It places no bound on which job is won or on the final commute. Factor the slot's own wage premium separately. Fall back to the original calculation for a changed decay time or extreme exponent. Rebuild on every repricing. Geometry is local to one turn.
- Individual slot scans still check skill, acceptance, retention, vacancies and road availability. Maintain separate workers, wages, grants, assignment rows, routes and costs for the original areas. The 5,400 s inclusive daily limit uses the original outward and return legs. Shopping and development never use the grouped weights. The prototype materializes a double row per active home for fast lookup, trading memory for fewer repeated exponential evaluations.

## Reproduce

From the repository root, use .NET 8 and Python 3.11+ with NumPy. Keep both runs sequential and use the same executable. Each export writes about 1 GB to an ignored directory. The optional time limit can stop the run during shopping. A completed clearing checkpoint is sufficient for the employment comparison. An incomplete opening time is reported as null. Do not compare truncated shopping times.

```powershell
$city = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json'
python tools/la-preview/benchmark/run.py --labour-grid --hierarchical-work --ten-minutes $city | Out-File -Encoding utf8 prototype.log
dotnet tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll --labour-grid --ten-minutes $city | Out-File -Encoding utf8 baseline.log
python tools/la-preview/benchmark/compare_districts.py baseline.log prototype.log
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~EmploymentDistrictTests|FullyQualifiedName~LabourGridTests|FullyQualifiedName~TrafficRegistryTests"
```

[compare_districts.py](compare_districts.py) checks matching city and library hashes and byte-identical area metadata and travel tables. It checks every positive assignment for legal opening times and the inclusive daily limit, and checks local worker and position limits and city totals. The local change measures use original worker or job stock as denominator. The sum of absolute flow changes counts both ends of a reassignment.

The bridge test uses a smaller target to exercise grouping and repricing through a full live turn. The analytical tests exercise asymmetric costs, a missing direction, the exact 300 s spread, 5,400 vs 5,401 seconds, changed prices, unknown times and both travel storage layouts. The predeclared review criteria are recorded under GP-169 in [the registry](../../../docs/traffic/validation/scenarios.json).
