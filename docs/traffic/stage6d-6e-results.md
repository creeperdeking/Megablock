# Stage 6D / 6E · LTM10 representative weekday

11 December 2026 · Development evaluation

**PASS_PHYSICS / PERFORMANCE_PENDING. Accept the single-day cycle for development. Keep production release open for the large evening backlog, statistical attribution limits and runtime. All retained runs are independent single days. No overnight simulation or steady-state inference.**

## Reproduction and scope

The initial clean tree was `09dad7a`. The [migration baseline](validation/baseline-manifest.json) and local `archive/traffic-ctm-pre-ltm10` at `4b89e112b96754c92a367e94c0c3cb1aaf0ac997` remain unchanged. No archived solver participates. See [architecture](README.md), [registry](validation/scenarios.json), [run commands](validation/README.md) and [raw sample summaries](validation/weekday-samples.json). The latter includes SHA-256 checksums for private full JSON exports under `.godot/6d-v2`. Preview files are in `.godot/6d-preview`. Keep output folders unique.

Stage 6D implementation `7b2e9e4` includes the shared LTM, admission ledger and causal return schedule. The large-city benchmark assembly froze the implementation before the final test-service feasibility extension and removal of the optional second day. All retained timings start empty and cover one day. The city has no prescribed test-service caps. Its normal path uses the same maturity offsets, grant order and accounting. The frozen assembly and data stayed separate from subsequent builds. The host was Windows x64, Intel family 6 model 142, .NET SDK 8.0.428, Release, VSTest 17.11.2. The existing offline harness linked model, IO and test sources against cached xUnit dependencies after the earlier NuGet credential failure. Test command from the repo root, after building the game with the project .NET SDK instructions:

~~~powershell
dotnet build .godot/study-7d-investigation-ed77af7/localtests/Megablock.LocalTests.csproj -c Release -o .godot/6d-check --no-restore --nologo -v q
Copy-Item tests/bin/Release/net8.0/Megablock.Tests.*json .godot/6d-check -Force
dotnet vstest .godot/6d-check/Megablock.Tests.dll --TestAdapterPath:.godot/6d-check
~~~

Run the filtered benchmarks with the environment variables in the validation README and the same VSTest command plus `--Tests:WeekdayTests.Measure` or `--Tests:TrafficStudy.ColdRun`. The normal suite skips opt-in workloads explicitly.

### Hard gates

The normal suite passed 331 tests with 9 opt-in checks skipped. Separate opt-in runs verified all four static buckets, source and sink grant sums and both unchanged preview series hashes. See the [baseline manifest](validation/baseline-manifest.json) for the frozen input and preview checksums. The older 160-block city was unavailable. The [ten-minute series](validation/weekday-bins.json) contain work and shopping increments and network inventory, one set per distinct activity case. Cold city repeats matched exactly on their flows, stock, grants, arrival keys, time integrals, access summaries and reported hotspots.

The initial full-city trial stopped at step 4,319 with an absolute residual of 1.82e−5 vehicles. Many small cohort additions had accumulated error in the two scalar global sums. Compensated summation for full-day offered and arrived totals brought the maximum network discrepancy to 8.15e−10 in all three reruns. No relaxation of tolerances, no altered physical grants and no positive stock cleanup. Maximum physical key error 2.56e−8, maximum link excess 2.31e−10, maximum activity balance error 5.68e−8, maximum individual cohort identity error 2.16e−11. Up to 1.15e−11 vehicles in one arrival group awaited roundoff reconciliation. End unassigned total 2.15e−11. Retry counts include repeated checks on such residues.

The frozen city has 208 blocks, 689 nodes, 221 junctions, 1,792 links and 6,480 served tours. The actual grid was 10 s, limiting link 0. Both legs together use 237,498 slots and 336,261 transitions including source splits. Outbound has 35,210 slots and 43,064 road transitions. Returns have 202,288 slots and 248,599 road transitions. Both use a single physical history (430,080 bytes) and one 24,699,808-byte maturity calendar. Served 218,629.486, unsupported 5,892.800, policy rejected zero, intrablock zero, direct zero. Frozen served demand is unchanged. The static assignment includes all four desired buckets, including planned returns that can be delayed in the physical model.

## GP-017 · Controlled evidence

- **A/B/C.** One hundred work vehicles arrived and returned on both 10 s and 5 s grids. Early credit survived a closed sink. First payment followed actual arrival by at least one step. Shared 60/40 source stock received 15/10 under a 25-vehicle grant on each leg. Denied stock never generated an admission.
- **D/E.** Two homes offered 100 each to one activity. The blocked source had zero claims or releases. With admission followed by a prescribed closure through 1,800 s, the original travel-time-only guard assigned 52.497 to A and 47.503 to B when the actual amounts were 100 and zero. B also released 47.503 early. This crossed both review thresholds. The bounded correction tightens the eligibility envelope for prescribed service. It never gives extra physical capacity. The closed branch now receives zero before reopening and both totals settle to 100.
- **F.** The unequal case combines 1,255 m at 10 m/s with a 100 m continuation. True by 600 s for the longer path was 77.417 under free flow. Assigned 77.875 at L10 and 77.458 at L5. Releases were 76.208 and 76.625 respectively. The discrepancy at that window is under one percentage point. Earlier credit than the discrete minimum fails the test.
- **G/H/I/J.** Shared accesses keep destinations, work, shopping and shopping bins distinct. The shopping shifts were 0, 1 and 3 hours. The cold 23:30 cohort stayed live with a request due next day at 00:30. An excluded 00:30 prior-day request did not create vehicles. Both road legs were occupied at midnight. The simulation stops there even with unpaid credit and vehicles still in transit.
- **K/L/M/N.** A two-access asymmetric activity queued all 100 released vehicles while blocked and admitted 50 per legal exit on reopening. Opposite legs share one receiver. A direct 100-vehicle cycle had no road grants, while 100 lacking a return were rejected. Tiny blocked mass remained on the road. Tests also cover reverse enumeration, dropped sink totals and a duplicate source grant.

With the second movement open at 0.01 veh/s, at 1,800 s its measured exit upper bound was 17.6, assigned 17.5 and released 17.4. The last 100 m takes one tick, consistent with the 0.1 difference. This check uses a known mandatory movement schedule. It cannot resolve which home was delayed by endogenous receiving competition after a merge. Attributing aggregate arrivals back to individual homes remains approximate. The partial-cycle fixture separately reconciled 100 offered, 80 admitted, 60 arrived, 50 released, 30 admitted back and five home by 600 s.

## GP-018 · Controlled changes

With 480 trips and early work credit, raising the binding outward service from 0.5 veh/s to the open 100 m link budget raised first-bin activity arrivals from 295 to 472, releases from 290 to 464, and reduced the outward queue from 180 to zero. Relieving the return link preserved 472 arrivals while increasing first-bin home completions from 285 to 456 and reducing its queue from 174 to zero. Each intervention removed 86,400 veh·s of waiting, and reversing it reproduced the baseline discharge arrays. With the actual worker allocator, changing car share from 100% to 50% preserved 480 workers, halved scheduled vehicles and paid returns, and reduced queue time.

## Cold 208-block day

Work offered 144,532.575. By 09:00, 105,712.01 had reached work out of 122,502.80 offered to that point. All reached work by noon. Requests and payments peaked at 17:00, 8,431.07 in the bin. At midnight 132,931.447 had entered the return network and 113,500.30 were home. Shopping offered 74,096.911. At 18:00 there were 55,725.63 shopping arrivals from 57,795.59 offers. By midnight 66,090.101 had arrived, 66,088.061 had released, 64,115.014 had entered and 58,739.152 had reached home. No assumption of equal outbound and return peaks was made.

Across purposes 172,239.452 of 218,629.486 were home by cutoff. The other 46,390.034 comprised 599.024 queued outward, 7,407.786 on outward roads, 2.039 parked, negligible unassigned, 13,574.176 waiting for return admission and 24,807.008 on return roads. Unpaid requests 8,008.849 are liabilities, not extra vehicles. Of road mass, 357.232 was pending and 31,857.562 eligible. This is substantial carryover, far above the 0.5% road and 0.1% queue screens. The threshold-tail defect in GP-013 remains separately characterized. No assumption that the entire residual is numerical is warranted.

Accumulated road time was 905,438,943 veh·s and external wait 299,617,355 veh·s. The combined 5,512 s per offered tour is a censored exposure over both legs, excluding parking. It is not a completed-trip mean. Mixed-home eligibility covered nearly all 210,623 activity arrivals. Home 192 had an estimated 56.31 unpaid requests from 1,106.81 offers. At access 673 the work-return queue for home 81 accumulated 493,695 veh·s with only 33.78 grants. These are separate metrics. Exact final home arrivals are available by destination, while inferred activity access by home remains statistical.

At junction 55, approaches 1790, 1766 and 113 spent 66, 63 and 62 bins respectively at or above half storage (107.52 vehicles per approach). From 18:00 to 22:00 they discharged 33.8, 133.6 and 265.6 vehicles. Integrated through budgets were 4,259.5, 3,142.3 and 3,142.3, with left budgets of 1,120.6, 759.6 and 759.6. All three can feed link 672. The assigned signal plans provide service, but that cannot guarantee actual downstream space. Approach 1790 recovered to 1,047.4 exits in the final two hours while 1766 saw only 27.5. At junction 39, link 1288 discharged 5.6 against a through budget of 5,147.2 in the same four hours. These are potential shared receiving or turn constraints. Static budgets alone cannot isolate the binding resource on each tick. The full-day backlog warrants further gameplay investigation.

## Single-day sensitivity

The 25-block TrafficStudy.Small fixture uses the 5 × 5 alternating parcels and default settings identified in the baseline manifest. L10 and L5 both completed 1,666.485 tours, with zero external waiting and 488,534.339 veh·s on roads (difference below 0.000001 veh·s). Each left less than 4e−11 live. Integration took 3.586 and 8.344 s respectively. This uncongested result does not establish citywide sensitivity. The optional 208-block L5 run was omitted. The single-day scope supersedes the earlier continuous-day proposal. No activity stock is imported from yesterday or simulated into tomorrow.

## Runtime and profile

Fresh processes warmed up on a separate small fixture before cold compilation. Wall time includes checks and normal bin reporting. Export, JSON serialization, assertions and renderer are outside the timed interval. The machine was shared and load was uncontrolled. The extra audit preview is outside the three timing samples. Report transfer and end-to-end rendering cost were not measured.

| Run | Demand | Setup | To 09:00 | Integration | Physical | Schedule | Attribution | Slowest physics bin | Total seconds |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Cold 1 | 1.17 | 3.67 | 28.12 | 919.71 | 494.56 | 265.21 | 156.98 | 10.96 | 924.55 |
| Cold 2 | 1.94 | 7.24 | 26.80 | 1154.28 | 594.08 | 367.51 | 189.46 | 17.37 | 1163.47 |
| Cold 3 | 1.97 | 6.26 | 27.79 | 1153.02 | 595.67 | 367.35 | 186.41 | 11.23 | 1161.25 |

Median integration was 1,153.02 s, about 19.2 times the 60 s initial goal. Schedule and attribution are disjoint from physics and together consumed 46–48% of wall time, well above the 20% review level. The attribution column includes committed source splits, calendar releases and grouped claims. Bin diagnostics include the activity audit. Peak working set ranged from 326 to 423 MiB. Estimated indexed storage was 299,943,968 bytes under the 512 MiB solver ceiling. Actual process working set includes the runtime and compiler inputs.

The three new cold preview samples took 64.00, 65.87 and 73.32 s, with median 18.88 s to 09:00. Migration medians were 47.69 and 13.98 s. Do not assign this whole difference to activity overhead. Full days also have 202,288 more road slots, changed congestion and actual return traffic. The first cold full day advanced 1.02 billion maturity deliveries, 1.12 billion requests, 1.42 billion transition applications and 749 million claim visits. It retained 3,702 work and 216,684 shopping cohorts with up to 350,351 active source records and 768,301 pending claim contributions. Physical commit/application took 273.38 s, compared with 127.62 s in grants and 92.20 s in maturity.

## Development and release

Godot 4.7.2 .NET, temporary headless harness using the actual panel and worker. Loaded the frozen city, calculated assignment, switched static overlays and canceled at step 2,151. The panel processed 767 frames before cancellation, with a maximum reported delta of 148 ms. A controlled in-memory two-block assignment completed a 144-bin weekday twice with identical discharge. Verified stale worker rejection after a curve change, clock scrubbing and both dynamic overlays without replacing the report, curve edit, undo, redo and delay invalidation. An off-screen 1440 × 900 capture confirmed control fit. The harness was removed. Sustained rendered interaction and full-city panel completion were not measured. The saved city hash remained unchanged.

Stage 6F should measure recipient-slot coalescing before writing maturity contributions under exact parity. Separately profile the source-record search and the cost of revisiting very small positive shopping claims, including warm-day tails. Preserve every grant, legal delay, physical inventory and return liability. Do not drop traffic or batch credits to reporting bins. The substantial late backlog needs a separate gameplay check on receiving competition and shared access. Do not infer city-scale home accuracy from conservation. GP-027 empirical validation remains NOT_MEASURED. Other future capabilities are unchanged.
