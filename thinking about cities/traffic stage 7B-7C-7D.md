# Boulevard traffic experiments, stages 7B.4–7D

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

The 5×5 CTM gate found an independent bug. A slot untouched on the next write could still be read two steps later if its cell stayed active. An alternating one-tick fixture reproduced 120 vehicles of error. `107afef` clears vacated cell slices and keeps the existing 1e-8 cleanup. The 5×5 day residual fell from 0.069428 to −2.47e-9. Its 9,360 fallback steps are unchanged. The pre-change R0 morning and corrected run agree at the recorded precision on arrivals (103541.819), road (20267.841), queue (175.077), raw wait (838879.780) and pre-step road seconds (88154514.278). The corrected morning wait is 219393.788. The 619048.300 vehicle-second gap includes the endpoint adjustment. The cutoff is a constant, so no alternate cutoff was applied.

Scalar physics medians and ranges over three samples after warm-up, step 5 s, paired histories at 24 bytes per entry. Both sides exclude setup. The CTM microbenchmark advances four cells per link and keeps fewer diagnostics.

| Workload | Scalar LTM | Four-cell CTM | CTM/LTM |
|---|---:|---:|---:|
|100 loaded, day|0.337 (0.275–0.351)|0.700 (0.690–0.700)|2.08×|
|1,792, two hours|0.465 (0.426–0.669)|0.557 (0.434–0.585)|1.20×|
|1,792, day|4.364 (4.167–5.021)|9.924 (8.804–11.281)|2.27×|

The last run completed 179,820 vehicles, with residual −5.24e-10. The shared tag follows both writes. Delay splits are cached at setup. Tests cover interval gaps, excess service, disjoint caps, overlap rejection, crossing a bin, distinct connector capacities, topology, non-source offers, short links, fractional delay and ring reuse.
