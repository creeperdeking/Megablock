> Historical snapshot. See the [current solver and acceptance policy](../docs/traffic/README.md).

# Boulevard traffic experiments, stages 7B.4–7D

**Decision — keep the current game solver and defer Stage 6D.** All outbound days completed. At 5 s the new link transmission model (LTM) took 80.33 s against 121.77 s for the refreshed aggregate cell transmission model (R0 CTM). At 10 s it took 30.87 s but almost doubled external waiting relative to L5. All tested LTM steps completed too many trips by 09:00 and recovered too quickly in aggregate against the matched CTM. The report below separates these gameplay differences from the numerical and conservation checks.

## Baseline and comparison rules

The optimized baseline is `3d696be698a96cb00c204c581e6a632529042b79`. The initial working tree contained the nine follow-up changes over `7598f3b`. The frozen revision contains those changes and was clean. All 288 original tests passed. The Release test executable was retained locally under `.godot/traffic-baseline-3d696be`. The earlier commits `0c42a8b`, `6619536`, `21e0dca`, `0f3648e` and `9c82263` are in the history. The repo copies of the 6C and 7A–7B notes include the relevant results and follow-up. The old dynamic implementation note predates the cold-start button.

The active save is named Uniform zoning in the catalog. Its dimensions and demand match the earlier Los Angeles case. SHA-256 of data/city.json is `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F`. The alternate save contains 225 placements. No separate 160-block save was present. The active city has 208 blocks, 221 junctions, 1,792 links, 6,480 tours, 35,210 link commodities and 64,931 transitions. The schedule serves 218,629.486 vehicles. Unserviceable demand is 5,892.800 vehicles. Policy rejection is zero.

Release .NET 8.0.34, Windows 10.0.26300, i5-10210U, eight logical processors, 16 GB. No renderer, debugger or production packet observer. Each city sample starts a fresh process, warms the code on a tiny separate fixture and starts the measured simulation cold. Wall time covers integration including reporting within steps. Setup includes physical compilation and engine allocation. Demand compilation is separate. All times are in seconds. Runs are deterministic, with no random city seed.

Major roads are the top 10% by assigned daily outbound work plus shopping volume, ties by link ID. Flow error is the sum of absolute link-bin discharge differences divided by total reference discharge on these roads. Compare bin-end inventory peaks with at least five reference vehicles. Congestion means at least half the link storage occupied at bin end. Compare first and last such bins and count unmatched crossings separately. These are whole-link stocks, distinct from external queues and lane-specific standing queues.

## 7B.4 · Time accounting

`928e93c` adds TrafficTimeAccounting to the two experimental runners. AggregateRun offers, measures, integrates and then removes empty queues. MatchedReference injects before DynamicDay's schedule, release, measure and physics. The scalar engine adds the offer before sampling. RoadFlow.RunCorridor adds offers before entry but has no legacy time integral. The test CTM adapter measures after offers. Legacy road time samples start stock.

For an empty source offering 5 and entering 5 in five seconds the trace is Q0=0, available=5, Q1=0. Raw time is 25 vehicle-seconds, held and trapezoidal time both zero. With Q0=4, offer=2 and grant=3 the same measures are 30, 15 and 17.5. Comparisons integrate successive endpoints by trapezoids. Raw less held equals step times actual admissions plus queue cleanup. Zero-road completions bypass queues. Existing fields retain their legacy meanings. The aligned ten-vehicle pulse gives 100 road seconds, zero corrected wait and 50 raw queue seconds.

The fixed closure screen against 5 s gave the following percentage gaps in total vehicle-time. The 25 s case uses a 100 s closure and 150 s offer as in the previous screen. The others use 60 and 120 s respectively.

| Step | Raw gap | Trapezoidal gap | Raw queue | Corrected queue |
|---:|---:|---:|---:|---:|
|10|7.84%|0.16%|1621.44|421.44|
|15|15.67%|0.33%|2209.68|409.68|
|20|24.19%|1.22%|2896.64|496.64|
|25|19.38%|0.35%|6869.80|3119.80|

## 7B.5 · Baseline checks

The 5×5 CTM gate found an independent bug. A slot untouched on the next write could still be read two steps later if its cell stayed active. An alternating one-tick fixture reproduced 120 vehicles of error. `107afef` clears vacated cell slices and keeps the existing 1e-8 cleanup. The 5×5 day residual fell from 0.069428 to −2.47e-9. Its 9,360 fallback steps are unchanged. The pre-change R0 morning and corrected run agree at the recorded precision on arrivals (103541.819), road (20267.841), queue (175.077), raw wait (838879.780) and pre-step road seconds (88154514.278). The corrected morning wait is 219393.788. Raw minus held-end is 619048.300 vehicle-seconds. Including the endpoint adjustment, raw minus trapezoidal is 619485.992. The cutoff is a constant, so no alternate cutoff was applied.

Scalar physics medians and ranges over three samples after warm-up, step 5 s, paired histories at 24 bytes per entry. Both sides exclude setup. The CTM microbenchmark advances four cells per link and keeps fewer diagnostics.

| Workload | Scalar LTM | Four-cell CTM | CTM/LTM |
|---|---:|---:|---:|
|100 loaded, day|0.337 (0.275–0.351)|0.700 (0.690–0.700)|2.08×|
|1,792, two hours|0.465 (0.426–0.669)|0.557 (0.434–0.585)|1.20×|
|1,792, day|4.364 (4.167–5.021)|9.924 (8.804–11.281)|2.27×|

The last run completed 179,820 vehicles, with residual −5.24e-10. The shared tag follows both writes. Delay splits are cached at setup. Tests cover interval gaps, excess service, disjoint caps, overlap rejection, crossing a bin, distinct connector capacities, topology, non-source offers, short links, fractional delay and ring reuse.

### Continuous rush through 09:00

Each row here is a separate 54-bin screen. The repeated R0 measurements below use checkpoints in the day runs. Times exclude demand and setup. The middle pair of columns count transfers across link boundaries, so one trip contributes on every road it traverses.

| CTM | Cells/link | Step | Setup | Physics | Wall | Admitted | Discharged | Arrived | On road | Held | Removed |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
|R0|4|5|2.82|54.53|55.82|1662710|1642442|103541.8|20267.8|175.1|9.47e-6|
|R1|4|6.897|4.32|36.97|37.81|1662915|1642695|103551.9|20219.4|213.4|3.97e-6|
|R2|2|5|9.11|33.94|34.82|1689678|1671208|105422.4|18469.8|92.5|3.91e-6|
|R3|2|13.636|3.90|10.79|11.10|1690175|1671843|105441.3|18332.2|211.2|3.24e-8|
|R4|1|5|3.39|24.84|25.56|1715271|1698375|107040.9|16895.0|48.8|6.32e-7|
|R5|1|27.273|6.33|12.93|13.40|1715705|1699007|107047.6|16697.9|239.2|0|

Vehicle-seconds rounded to units. Arrival gap is signed relative to R0. Destination L1 sums absolute cumulative arrival gaps by destination, purpose and leg. Peak misses count major roads exceeding 10% inventory error. Shift counts are crossings differing by more than one bin, followed by unmatched crossings.

| CTM | Old road | Road | Raw wait | Held-end wait | Wait | Arrival gap | Destination L1 | Flow error | Peak misses | Shifts / unmatched |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
|R0|88154514|88205184|838880|219831|219394|—|—|—|—|—|
|R1|88076993|88146715|1140303|286707|285971|+0.01%|10.25|0.026%|0|0 / 0|
|R2|84885859|84932033|760889|141428|141197|+1.82%|1880.62|2.035%|9|1 / 2|
|R3|84646594|84771587|2041609|353789|352348|+1.83%|1899.52|2.048%|9|1 / 2|
|R4|82155314|82197552|716005|96325|96203|+3.38%|3499.09|4.075%|10|5 / 2|
|R5|81771128|81998827|3852584|477704|474443|+3.39%|3505.82|4.034%|11|5 / 2|

R1 is the closest alternative but raises corrected waiting by 66,578 vehicle-seconds (+30.35%) and the peak external queue by 38.36 vehicles (+21.9%). R2–R5 exceed 1% in arrivals. R4 and R5 also exceed 5% in combined time. Removing the raw charge reduces the apparent R5 waiting gap from 3,013,704 to 255,049 vehicle-seconds. Substantial differences remain at fixed 5 s when only cell length changes. No alternate cleared the complete screen, so only R0 and matched CTM went on to full days. R0–R5 all had zero fallback steps in this window. The actual grid divides 600 s evenly.

## 7C · Destination-labelled link transmission

`0596167` adds MaturityCalendar. Each immutable slot has m+2 records in flat arrays. An active list for each due tick joins contributions for the same slot and epoch. Absolute tags detect overwrites and stale deliveries. For forward travel time (m+f)h a grant in step j releases (1−f) times the grant at j+m and the remainder one step later. The history lag uses m−1+f. Both use the same snap rule. Four vehicles on a 384 m road release 1.8816 and 2.1184 at steps 5 and 6 for h=5. At h=20 the split is 2.4704 and 1.5296 at steps 1 and 2. A separate cumulative interpolation oracle checks every label for 5,000 ticks with seed 753, idle gaps and repeated wraps. Storage is 24 bytes per slot descriptor, 20 per possible pending record and four per bucket head, plus managed array overhead.

`3ff2402` adds LinkBoundaries, MulticommodityLtmRun and the link-only PhysicalRunInput path. It keeps DestinationRouting, timed bin rates, zero-road arrivals and compiled signal groups. No cell array is built. Both runners expose IOutboundRun and AggregateReport. A step offers demand, releases due mass, reads frozen A/B histories, builds requests, grants synchronously and schedules only actual admissions. Each debit and credit uses the same grant. Only entry applies the downstream split, with the last recipient receiving the residual. History stores two doubles and one shared absolute tag written last. All delay weights are precomputed. ScalarLtmEngine remains an independent corridor reference.

`ffc4832` checks links and keys. Before service, eligible stock agrees with delayed admissions less current departures, before capacity capping. After service the sum of transit and eligible stocks must agree with physical inventory. Each destination × purpose × leg balances scheduled, held externally, held on roads and completed. City checks run at bin boundaries with sending, receiving, capacity and storage checked each step. Debug fixtures also audit an independent admission/departure ledger per slot every step. The per-link bound is max(1e−9, 32 binary64 epsilons × cumulative scale). The network and each key use max(1e−7, 1e−10 × offers). No positive LTM cleanup. When cancellation leaves scalar sending just below independently conserved eligible stock within link tolerance and capacity permits the whole stock, the runner uses that stock and counts the reconciliation. It still checks the original grant limit.

Tests compare all step admissions, exits, A/B, sources and completions against scalar full histories on 1, 2, 10 and 100 links, including 40/60 labels, closures, fractional caps, a second pulse, a 50 m connector and a 5 km road. The saved-city replay separately checks work out, work back, shop out and shop back against static assignment. Return offers in tests are exogenous. The chronological two-batch diagnostic exposes overtaking. After two five-vehicle pulses and a closure until 50 s, strict FIFO serves 5 older and 0 younger vehicles first. Proportional mixing serves 2.5 of each. Both labels ultimately receive 5.

### Synthetic integration gate

`b8f06a5` measures four bins from cold after a separate one-bin warm-up. These are disjoint 384 m chains, 2×5, 10×10 and 112×16. Half offer 0.3 veh/s, half offer 1.2 veh/s with the final road restricted to 0.4 veh/s. The first bin loads the roads and the following three drain them. Wall seconds below are individual diagnostic samples, including reporting. The CTM uses the matched triangle.

| Links | Labels/link | CTM 5 | LTM 5 | LTM 10 | LTM 20 |
|---:|---:|---:|---:|---:|---:|
|10|1|0.0172|0.0073|0.0030|0.0015|
|10|8|0.0694|0.0298|0.0130|0.0052|
|10|32|0.3269|0.1209|0.0494|0.0378|
|100|1|0.2447|0.1156|0.0862|0.0387|
|100|8|0.1588|0.0417|0.0332|0.0102|
|100|32|0.7554|0.1426|0.0650|0.0448|
|1792|1|1.0865|0.4553|0.3602|0.0885|
|1792|8|2.3660|0.8712|0.2917|0.1354|
|1792|32|4.6238|1.9412|0.8328|0.4367|

The largest 32-label case cleared 2× at 5 s (2.38×). It completed 50,400 vehicles and drained to zero live records. CTM removed 0.001337 vehicles. CTM peak was 229,376 cell slots. LTM peak was 360,192 simultaneous records, with separate maxima 344,064 pending and 57,344 eligible. The LTM calendar used 9.40 MB and histories 0.82 MB in the 38.12 MB estimate. The process peaked at 237 MB, shared across the synthetic sweep. LTM measured 40 bytes including the stopwatch, CTM 8.53 MB, both zero generation-0 collections in that pair. LTM spent 0.074 s reading budgets, 0.325 s maturing 9.48 million entries, 0.479 s requesting and granting, 1.048 s committing and 0.009 s on checks. There were 9.85 million eligible visits, 0.475 million source visits and 9.42 million transitions. These results justified testing urban nodes.

## 7D · Intersections and shared storage

`e5dc436` adds UrbanNodeAllocator. Each approach splits total sending among eligible slots in proportion to stock. The allocator scales left/U-turn requests by the shared 0.5 × green × h budget and through/right/signal-sink requests by 1.0 × green × h. Opposing approaches get independent budgets. It then applies any fixture service limit once per movement and scales all provisional road and source requests to a receiver by a common factor. Unused service stays unused. Access sources bypass signals, access sinks share upstream sending, and sink receiving is unlimited. No decision uses an inflow from the current interval. The allocator uses precompiled junctions, the existing PhysicalService, DynamicDay budgets and assigned Movement.Daily rates. A missing phase adds qualifying requests once per approach group, visiting only affected junctions. Tiny scheduled greens follow CTM behavior.

`0bbedfb` and the follow-up tests exercise the following cases.

- Identical last-cell requests give the same CTM and LTM movement grants with scheduled and missing phases. Six labels across three movements at a crossing trigger one evaluation, even with a second unrelated junction. Existing oversaturation tests retain infinite static saturation with finite physical service.
- Requests of 2.5 left and 2.5 through produce 0.5 and 2.0 with greens 0.2 and 0.4. Closing the turn produces 0 and 2.0. Two requests of 3 into a receiver with space 4 produce 2 each, including competition from a mid-edge source. Two labels cannot each consume the same partial-step cap.
- On a 100 m approach with 28 spaces, closing one turn through 210 s reduced through discharge from 6.7269 vehicles in [10,30) to 0.6068 in [190,210). The sources held 156.911. At reopening, 4.5362 turned but only 0.16554 entered the approach in the first interval, exactly the space available from the delayed record at 195 s. Both labels eventually delivered 300. Shared storage constrains the initially open movement without enforcing strict FIFO.
- In the permanent-closure intervention, both engines ended 30 minutes with 28 delivered through, zero delivered to the closed branch, 28 on the approach and 544 held externally. Raising the turn road from zero to 3,600 veh/h produced 600 deliveries, 300 per branch, and zero queues. CTM vehicle-time fell from 852,232 to 24,860 seconds, LTM from 852,330 to 24,860.
- Four roads filled through real admissions under a temporary closure. Even after it expired, each faced a full downstream receiver. All 2,400 offers remained accounted for, with 112 on roads, 2,288 queued, zero completions and zero transfers. Other tests cover asymmetric diamonds, immutable blocked choices, reversed request order, a T-junction, a 50 m link forcing 2.5 s and a 2 km link with no subdivision.

## 7D.3 · Cold city comparison

Both references use four 96 m cells on a 384 m road. R0 uses the existing 5 m/s backward wave. Matched CTM and LTM use C/(jam density − C/free speed), approximately 4.808 m/s at 50 km/h, 0.28 veh/m and 1 veh/s. The forward delay of 27.648 s allows all five requested LTM steps here. Each configuration recompiles the same bin rates. No routing cache, rendering, warm traffic day, endogenous returns or traffic-dependent route choice was used. The four saved-city static buckets passed an independent replay of each tour. No scheduled trip here completed via a zero-road branch.

On the synthetic 5×5 day R0 and L5 both completed 1,666.485 vehicles, with 244,267.2 road vehicle-seconds and zero held waiting. Wall times were 4.634 and 2.903 s, physics 4.496 and 2.766 s. R0 removed 2.275e−5 and ended with 28 live slots (8.30e−7 vehicles). L5 drained all slots, with an A−B sum of −8.21e−12 from cancellation. Peak resident records were 3,840 and 5,760. Fallback occurred in 9,360 and 60 steps respectively. Agreement on final arrivals does not imply the same small residual requests.

### Cost

Three fresh Release processes per key configuration. Each entry is a median with range where shown. Checkpoints use elapsed wall time from midnight. Setup includes physical compilation, routing, schedules and solver allocation, excluding the separate demand load/compile. Physics is a subset of wall. Scheduling and measurement also contribute to wall. The other steps have one sample each. Times varied substantially on this laptop. Other development activity overlapped some samples, particularly the slow first R0 day. These are engineering measurements with substantial timing uncertainty. Separate histogram and trace runs are excluded.

| Model | Demand | Setup | 05:20 | 09:00 | 24:00 | Physics day | Slowest physics bin |
|---|---:|---:|---:|---:|---:|---:|---:|
|Matched|0.78|2.96|2.03 (1.97–7.22)|52.13 (35.10–55.81)|134.37 (112.71–144.84)|131.21 (110.24–141.63)|4.53 (4.34–4.70)|
|R0|0.91|2.69|2.08 (1.96–8.07)|34.65 (29.91–85.36)|121.77 (109.56–232.16)|119.01 (107.18–226.59)|4.16 (3.75–8.99)|
|L5|1.00|2.78|2.41 (2.26–3.76)|22.67 (22.01–41.63)|80.33 (77.00–100.74)|79.26 (75.94–99.38)|1.87 (1.27–5.01)|
|L10|0.83|2.50|1.06 (0.96–1.79)|8.57 (7.59–9.81)|30.87 (28.37–31.08)|30.34 (27.92–30.59)|0.68 (0.58–0.82)|
|L15|0.76|2.62|0.75|5.38|17.74|17.41|0.32|
|L20|0.71|2.59|0.62|4.37|14.00|13.73|0.26|
|L25|0.73|2.66|0.57|3.64|18.01|17.66|0.45|

The separate 32- and 54-bin L5 runs took 2.19 and 23.90 s. L5 missed all four initial speed targets (10 s rush, 60 s day, 1 s slowest bin, 2× R0). Median wall speedup was 1.52× versus R0. L10 reached 3.94× and passed those four initial timing thresholds. L20 reached the preferred thresholds on its one sample. Interpretation depends on the accuracy results below.

### Physical results

At 05:20 matched CTM and L5 had 595.080 and 595.079 completions, 322.828 on road and no held queue. Corrected road seconds were 299,544 and 299,816, with 0.073% major discharge error. No meaningful peak or congestion crossing yet. Relative errors with a zero denominator are unavailable. The table gives vehicles and trapezoidal vehicle-seconds. All configurations ended with zero external queues. Peak external queue equalled the 09:00 held count in each case.

| Model | Arrived 09:00 | Road 09:00 | Held 09:00 | Road time 09:00 | Wait 09:00 | Arrived day | Road time day | Wait day |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
|Matched|103448.94|20354.43|181.36|88392028|226136|218629.4850|212369541|429545|
|R0|103541.82|20267.84|175.08|88205184|219394|218629.4850|211445060|416841|
|L5|106756.46|17173.95|54.33|82924842|106365|218629.4859|175115613|169267|
|L10|106818.34|17064.65|101.75|82702257|203673|218629.4859|174397942|329571|
|L15|106875.62|16963.11|146.01|82499568|292880|218629.4859|173721935|482000|
|L20|106931.93|16865.39|187.42|82290654|374863|218629.4859|173052673|625747|
|L25|106979.24|16779.30|226.20|82135101|451125|218629.4859|172488232|762250|

### Accuracy gates

Compare each LTM step with matched CTM first. Each pair is rush / day. Errors for major entries, discharge and mean occupancy use reference-weighted absolute link-bin differences on 180 links. All city roads have the same storage, so weighting road seconds gives the same relative occupancy error here. For mixed lengths the comparison script's occupancy field weights by storage. Peaks use the 178 roads above the five-vehicle threshold. No major link had an external source queue of five vehicles at a bin endpoint, so that local percentage gate is unavailable. Whole-network queue peaks above were sampled each step.

| Step | Arrival gap at 09:00 | Total time gap % | Entry error % | Flow error % | Occupancy error % | Inventory peak misses | Shift misses + unmatched |
|---:|---:|---:|---:|---:|---:|---:|---:|
|5|+3307.52 (+3.20%)|−6.30 / −17.63|3.72 / 5.98|3.78 / 6.14|5.55 / 13.68|9 / 11|5+1 / 37+2|
|10|+3369.40 (+3.26%)|−6.45 / −17.89|3.79 / 6.06|3.85 / 6.22|5.73 / 13.88|9 / 11|5+1 / 38+2|
|15|+3426.68 (+3.31%)|−6.57 / −18.14|3.86 / 6.13|3.91 / 6.30|5.90 / 14.07|9 / 11|5+2 / 40+3|
|20|+3482.99 (+3.37%)|−6.72 / −18.38|3.93 / 6.21|3.98 / 6.38|6.09 / 14.26|9 / 11|5+2 / 39+3|
|25|+3530.30 (+3.41%)|−6.81 / −18.58|3.98 / 6.28|4.04 / 6.44|6.24 / 14.42|9 / 12|6+2 / 39+3|

All steps miss the 1% rush arrivals and 5% combined time gates. Every step passes the 1% final arrival gate (about +0.00082 vehicles or +0.0000004% after CTM cleanup). All pass the 5% flow screen in the rush and miss it over the day. At L5 the road gap is −5,467,186 seconds (−6.19%) at rush and −37,253,928 (−17.54%) over the day. Waiting differs by −119,772 (−52.96%) and −260,279 (−60.59%). Day road errors across L10–L25 range from −17.88% to −18.78%. Their day waiting gaps are −23.27%, +12.21%, +45.68% and +77.46%. Every step needs review on both measures.

- Between 09:00 and noon alone, road seconds were 102,361,737 matched versus 70,579,428 L5. After noon the difference was only about 4,434. The faster recovery dominates the day gap. The early free-flow match and convergence after noon point to congested movement interaction. Matching the wave speed alone does little to explain it. Neither solver supplies ground truth for that interaction.
- At 09:00, all-link cumulative admission and discharge L1 gaps were 50,005 and 53,217 vehicles. By midnight those gaps were 0.014 and 0.015. Absolute cumulative arrivals by key differed by 3,307.52 in total, at most 364.28 for one key in the rush. Day key L1 was under 0.001, but the full key-by-bin arrival error was 4.94%. The final totals conceal timing differences. L5 major bin-end inventory and external queue errors were 5.72% and 25.95% at rush, 13.76% and 26.93% for the day.
- Largest rush discharge miss was 84.01 vehicles on link 74 in bin 50 (08:20–08:30). The largest day misses were 1326 in bin 65 (165.82), 1234 in bin 67 (164.37), 1772 in bin 67 (163.25), 76 in bin 67 (162.13) and 108 in bin 67 (162.05). Link 174's peak inventory increased by 33.88 vehicles (+244%). The largest first/last crossing shift was 17 bins on 1516. Links 1771 and 573 crossed in only one solver.
- Relative to legacy R0, L5 completed 3,214.65 more vehicles at 09:00 (+3.10%). Combined time differed by −6.10% / −17.26% and major flow by 3.66% / 6.01%. Day peak and timing misses remained 11 and 37+2. The R0 and matched full days removed 0.00081895 and 0.00081799 vehicles, including 1.73e−6 and 1.84e−6 from queues. Both ended with four live cell slots totalling 1.09e−7. Each had 2,160 fallback steps.

Larger steps versus L5 itself give a different picture. Relative errors here use L5 as the denominator. The daily combined metric hides an increase in real held waiting even after removing the raw offer charge.

| Step | Extra arrivals 09:00 | Day time gap | Day flow error | Extra day wait | Peak misses | Unmatched crossings |
|---:|---:|---:|---:|---:|---:|---:|
|10|61.88 (0.06%)|−0.32%|0.125%|160304 (+94.71%)|0|0|
|15|119.16 (0.11%)|−0.62%|0.244%|312733 (+184.76%)|0|1|
|20|175.47 (0.16%)|−0.92%|0.364%|456480 (+269.68%)|1|1|
|25|222.77 (0.21%)|−1.16%|0.464%|592984 (+350.33%)|1|1|

No matched crossing moved by more than one bin between the LTM steps and L5. All larger steps exceed the 10% external wait investigation threshold. In particular L10 is fast enough but has a 101.75-vehicle peak queue compared with 54.33 at L5. No step was accepted.

### Memory and work

Decimal MB. Array figures are solver estimates, excluding runtime overhead. The old CTM estimator covers five link-bin arrays and omits the extra two reporting arrays, key-bin arrivals, source diagnostics and some scratch buffers. The LTM estimate includes conservative scratch allowances. Process peaks include the runtime, input compiler and test host. Use these as independent checks against the 512 MiB solver-array ceiling. They do not prove a general memory advantage. Allocation is managed bytes on the integration thread. Collections are generation 0, with medians for repeated configurations.

| Model | Estimated MB | Process peak MB | Allocated MB | GC | Peak resident | Pending max | Eligible max | History / calendar MB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
|Matched|15.08|290|13.11|1|140840|—|—|—|
|R0|15.08|277|13.10|2|140840|—|—|—|
|L5|33.29|289|2.20|1|217806|211260|35210|0.77 / 5.77|
|L10|30.84|286|0.086|0|112067|105630|35210|0.43 / 3.66|
|L15|30.05|271|0.057|0|76720|70420|35210|0.34 / 2.96|
|L20|29.96|275|0.535|0|76630|70420|35210|0.26 / 2.96|
|L25|29.96|270|0.755|0|76557|70420|35210|0.26 / 2.96|

The separate L5 histogram pass counted 30,965,760 link visits (20,569,042 with eligible mass or unequal A/B, including last-bit differences), 61,931,520 delayed samples, 230,742,531 maturity deliveries, 230,781,202 eligible visits and 85,079,989 source visits. The 315,861,191 requests each pass through receiver accumulation and scaling. There were 423,991,135 transition applications, 2,160 fallback steps and 4,475 junction evaluations. R0 visited 926,047,692 commodities, made 316,642,909 requests and applied 424,965,317 transitions. The standalone L5 prefix and rush each allocated zero bytes during integration. The day includes allocating fallback calls. Ordinary propagation uses preallocated buffers without sorting. The preferred zero-GC day was missed for L5.

Histogram upper bounds in vehicles are 1e−12, 1e−9, 1e−6, 1e−4, 0.001, 0.01, 0.1, 1, 10 and above 10. Counts include all positive records. The raw profile also contains mass by band.

| Time | Pending counts | Eligible counts | Occupied due ticks |
|---|---|---|---:|
|05:20|0 0 0 4798 57308 51886 6680 0 0 0|0 0 0 0 0 0 0 0 0 0|6|
|08:00|0 0 0 4 1612 42003 64606 12337 110 0|0 0 0 0 1 29 130 553 666 116|6|
|09:00|0 0 0 8734 55014 70018 67032 10377 85 0|0 0 0 12 117 555 1725 1820 1791 327|6|
|17:00|0 0 0 352 19639 52505 17392 700 0 0|0 0 0 0 0 0 0 0 0 0|6|
|24:00|0 0 0 0 0 0 0 0 0 0|0 5 5 0 0 0 0 0 0 0|0|

### Physical checks and trace diagnosis

Across 30 cold-run files the city file hash was unchanged. Each final residual passed the stated bound. Core arrival, road, external queue, fallback and time series were identical across the repeats of each key configuration and on the corresponding step-trace reruns. The LTM runs also passed independent checks on the exported per-key balances. At the full city load the global bound is 2.19e−5 vehicles. The largest observed absolute LTM network residual was 1.87e−6, and the largest key residual was 2.24e−8 or less.

| Step | Guarded link-steps | Reconciliations | Max eligibility error | Max grant/storage excess | Fallback steps / junctions | Final eligible records / mass |
|---:|---:|---:|---:|---:|---:|---:|
|5|1757883|8517396|1.93e−10|1.82e−10|2160 / 4475|10 / 4.24e−8|
|10|877225|4193871|2.06e−10|2.06e−10|57 / 174|0 / 0|
|15|558352|2802387|4.92e−11|3.57e−11|38 / 116|0 / 0|
|20|418481|2114244|1.36e−10|1.36e−10|540 / 1140|14 / 7.54e−8|
|25|316835|1666153|4.11e−11|3.76e−11|432 / 1728|14 / 2.07e−7|

The shared LinkBudget guard flags a sub-tolerance negative raw bound or an overshoot of stock or room. Subtracting nearly equal cumulative counts can leave a signed difference after all slots have emptied. A persistent difference can trigger a guard again every idle step. These counts include those repeats and do not distinguish the four clamp sites. L5 had zero guard hits through 09:00. No above-tolerance violation was accepted. A−B summed over all links at midnight was 4.24e−8, 4.33e−11, 1.36e−10, 7.52e−8 and 2.08e−7 respectively. The separate positive record ledger above establishes which runs actually drained.

All LTM steps drained pending records and source queues. **The zero-activity check failed for L5, L20 and L25.** The trace shows zero signal grants before receiver competition on every remaining request. At 5 s, six slots remained on approach 1692 and two on 463, all left, with two through slots on 980. At 20 and 25 s there were also four left slots on 407. The missing-phase test ignores individual requests at or below 1e−8 vehicles. Even above that threshold, PhysicalService opens a phase only when the critical flow ratio exceeds 1e−8. For example, 1.45e−8 vehicles in 5 s triggers fallback but the through ratio is only 2.9e−9. A regression verifies this case and service at 6e−8. These balances are tiny but real. They were retained and reported. There was no change to service policy or mass cleanup.

The diagnostic L5 pass recorded 4,300,654 road requests in vehicle units, 3,623,256 after signal scaling and 3,200,456 after receiver limits. Repeated requests count again each step. Arrays in the trace split these by approach and group. Separate 5 s traces give the following checks on threshold crossings, using actual step endpoints. Six major roads differed by over 600 s on the first crossing and 46 on the last. Link 110 first crossed at 28,545 s matched and 30,160 s L5. Link 1516 last crossed at 41,980 s matched and 31,340 s L5, 10,640 s earlier. On 636 it was 6,095 s later. These are first and last threshold observations, which can span multiple episodes. Matched peaks on 1771 and 573 reached 99.16 and 100.58 vehicles, compared with only 7.21 and 6.03 on L5. A city average alone would miss this behavior.

### Decision and remaining risks

**Neither experimental configuration meets the complete objectives.** Retain both references and the current game path. L5 is faster than refreshed R0 but misses the initial speed targets and produces substantially earlier recovery. Larger steps improve runtime at the cost of sensitive source queues. The matched scalar fixtures support the link-delay mathematics. The urban experiments leave uncertainty about the effects of last-cell versus eligible composition and shared-storage spillback. They cannot establish that either solver is the better city model. Do not select a solver for Stage 6D yet.

One bounded profiling pass found 55.58 s of 91.33 s physics in application and commit, 19.04 s in requests and grants, 14.68 s in maturity and 2.03 s in budgets including history interpolation. Bin diagnostics took 0.16 s. Timing does not isolate interpolation from the rest of the budget loop, or accounting from commit. **One proposed next experiment** is to coalesce incoming branch grants by recipient slot within each step, using a touched list, before writing the two maturity contributions. This targets 424 million transition applications. Compare with the frozen L5 trace, per-key ledgers and existing timing screens. It would only address cost. The urban accuracy misses still require review before adoption.

The experiment carries no home identity on roads. Attributing arrivals proportionally to origins could release returns for homes that were blocked at entry. Production signal demand still mixes static movement streams. Signal sinks still consume through budget. Departure-curve edits still need reliable invalidation of the production stamp. LTM exposes no validated speed estimate. Discharge × length cannot establish instantaneous vehicle movement. Two through lanes supply all storage. A blocked turn can spill back through shared storage but the model cannot predict lane interference, lane changes or strict FIFO queue lengths. The shortest connector constrains the entire grid. Future highway merges, grade separation and compiled block bottlenecks need explicit node types and shared service contracts. No highway, internal block, lane-level or return model was introduced.

### Handoff and reproduction

- `928e93c`, `107afef` and `ce30a6c` cover TrafficTimeAccounting, AggregateCtm, ScalarLtmRun, the matched resolution option in PhysicalRun, and baseline test/benchmark changes. The independent stale-buffer correction was the only CTM physics fix. `0596167`, `3ff2402`, `ffc4832` and `b8f06a5` cover maturity storage, link propagation, ledgers and corridors. `e5dc436` and `0bbedfb` cover node allocation and urban fixtures. `ed77af7` adds the final TrafficStudy instrumentation, comparison script updates, extra regression checks and a MatchedReference guard against missing cell geometry.
- The Release suite grew from 288 to **334 passed**, zero failures. Opt-in benchmarks return early in ordinary test runs. The saved-city bucket test, scalar benchmarks, all 36 corridor rows and the cold city matrix were run separately. The .NET game build reported zero warnings and errors. Main still invokes DynamicDay.Run. Production cold start, optional warm-up, 5 s default, existing signal phases, map, routing and UI settings are unchanged.
- The retained revision uses physical overlap integration with uncovered gaps at capacity, one paired A/B tag, cached delay weights and once-per-approach-group fallback. No independent scalar optimization or phase retuning was applied. Limited samples for screening variants, combined timers, the missing 160-block save, the CTM estimate scope and variable machine load limit the comparison. No optional larger grid was run.
- Raw local outputs are in `.godot/study` and `.godot/traffic-7B-7C-7D-ed77af7.zip`. The latter contains the timed results, separate instrumented profiles, link-bin series, comparison summaries, scalar and baseline text logs and comparison script. The archive is local and excluded from Git. The original CTM measurement files predate the final trace and LTM ledger fields. They include the same common series. No city save is bundled.

From the repo root, use a fresh output directory and a fresh test process per case. The benchmark runs in the .NET tests without Godot. This example produces both primary comparison files. Use the same input hash as above for a replication.

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --no-restore
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = Join-Path (Get-Location) ('.godot/study-' + [guid]::NewGuid())
$env:MEGABLOCK_BINS = '144'
$env:MEGABLOCK_ID = '1'
foreach ($name in 'Matched','L5') {
    $env:MEGABLOCK_CASE = $name
    dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~TrafficStudy.ColdRun'
    if ($LASTEXITCODE -ne 0) { throw "Benchmark failed for $name" }
}
python -B tools/traffic/compare.py $env:MEGABLOCK_RESULTS Matched-1 L5-1 144
Remove-Item Env:MEGABLOCK_BENCH
```

Other cases are R0–R5, SmallR0, SmallL5, L10, L15, L20 and L25. Use 32 bins for 05:20, 54 for 09:00, 144 for midnight. IDs ending in 1 save compressed link arrays. IDs 2 and 3 save timing and summary data. IDs beginning with profile or trace enable separate histograms or step diagnostics. Each output file is created exclusively. The other gated filters are TrafficStudy.SavedCityStaticBuckets, CommodityBenchTests.Corridors, ScalarLtmBenchTests.Single_corridors_and_long_links and ScalarLtmBenchTests.City_sized_disjoint_corridors. The scalar fixtures write their own temporary text logs. In the JSON, wall, allocation and work counters are cumulative, physics is incremental per bin, and resident counts are snapshots. Use a case-sensitive reader for bins (count) and Bins (time series).
