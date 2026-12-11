# C3 OD statistical-delay estimate

Decision: **C3_PERFORMANCE_LIMITED**.

C3 finishes the small city and the full-scale outbound day, and it conserves mass. It does not meet the time target, and on the full-scale outbound day it is slower than the matched LTM. It is an estimator, not a physical loader and not a production solver. The LTM stays the production engine. No city intervention was run, because the full-scale estimate was not cheap enough to spend on counterfactuals.

## What was measured

One sample each, Release x64, one process, warmup outside the timed estimate. Host: Intel Core i5-10210U, 4 cores / 8 logical, about 17 GB RAM, Windows 10.0.26300, .NET SDK 8.0.428. Horizon 86,400 s. Estimation bins 600 s unless noted. Up to 4 paths, up to 3 passes. C3 stop guard 120 s. D stop guard 1,200 s. Study compile is the shared `StudyCase` compile and is not inside the C3 total.

The 208-block rows load `archive/traffic-ltm10-stage6e-reference:data/city.json`, SHA-256 `E99A1335EB04252AF10090A5D2A38924E766807551007690C3470963A17F6B94`, from a temporary copy. The working-tree save was not used. Offers are exogenous. Returns are not funded by this estimator.

| Case | Model | Offered | Arrived | Incomplete | Exposure (veh·s) | Excess over B0 | Consistency | C3 or D time | Peak backlog |
|---|---|---:|---:|---:|---:|---:|---|---:|---:|
| M02 25-block, both legs, scale 1 | B0 | 3,332.97 | 3,332.97 | 0 | 488,534 | 0 | free flow | 0.22 s | 0 |
| M02 | C3 raw, 1 pass | 3,332.97 | 3,331.20 | 1.77 | 507,858 | 19,323 | consistent | 0.66 s | 0.05 |
| M02 | C3 metered, 3 passes | 3,332.97 | 3,331.22 | 1.75 | 507,205 | 18,670 | consistent | 1.60 s | 0.03 |
| M02 | D LTM10 | 3,332.97 | 3,332.97 | 0 | 488,534 | 0 | matched B0 | 1.76 s | queue 0 |
| M05 208-block, outbound, scale 1 | B0 | 218,629.49 | 218,629.49 | 0 | 88,486,214 | 0 | free flow | 3.78 s | 0 |
| M05 | C3 raw | 218,629.49 | 218,628.78 | 0.70 | 169,728,257 | 81,242,042 | signal overflow | 33.34 s | 223 |
| M05 | C3 metered | 218,629.49 | 218,628.78 | 0.70 | 148,475,495 | 59,989,281 | signal overflow 570 veh, max bin 18% | 87.05 s | 223 |
| M05 | D LTM10 | 218,629.49 | 218,629.49 | 0 | 174,727,513 | 86,241,299 | residual 7e-7 | 40.33 s | road storage, not a virtual queue |
| M07 208-block, both legs, scale 0.50 | B0 | 218,629.49 | 218,629.49 | 0 | 88,486,214 | 0 | free flow | 12.69 s | 0 |
| M07 | C3 raw and metered | — | — | — | — | — | stopped at 120 s, 0 fitted passes | 120 s | not a completed day |
| M07 | D LTM10 | 218,629.49 | 218,629.49 | 0 | 88,486,214 | 0 | matched B0 | 506 s | queue about 0 |

M05 study compile was 2.58 s. Metered C3 split that 87.05 s into path compile 0.47 s, fits 22.52 s and replays 63.78 s, over 85 million gate visits. D loading excludes its own setup. Do not add the study compile into either total and then compare the sums as if they were the same boundary. On the matched loading boundary, metered C3 took 87 s and D took 40 s.

M02 metered excess is 5.6 s per offered leg on a day whose LTM queue is zero. The nonbinding screen was 5 s. M05 metered exposure is 15.0% below D. Metered excess over B0 is 30.4% below D's excess. Midnight arrival differs by under one vehicle. The 09:00 cumulative was not stored in this summary.

No tested action. Benefit and regret are not measured.

## Algorithm

C3 reuses the compiled legal DAG, source splits, continuation probabilities, signal greens and queue rates. It does not build static turn-ratio routes. Each OD queue keeps every positive-probability path when there are at most K, with the last branch taking the residual probability. Otherwise it draws K stratified quantiles with a stable per-queue offset, weight 1/K, and merges duplicates. K = 4. The small oracles use exact weights.

A gate is a junction or access node, not a road. One fit allocates the movements at that node across send, then signal group, then receive. Group 0 is uncapped, so an ordinary road is not closed by a zero green array. Groups 1 and 2 use the compiled green times lanes times 1,800 veh/h. A replay cohort is an original offer segment. Its endpoints are mapped through the frozen passage curve, split where that curve changes slope, and free-flow time is added after the gate. Passage is not deposited across a bin whose cap is closed. Mass still inside a closure or past the horizon stays unresolved. It is part of incomplete, not a second arrival, and it is not wrapped into the morning.

The first fitted replay is raw. Passes 2 and 3 are the metered estimate. Each pass refits from the latest replay and then replays the original offers again. Delays are not accumulated across passes. There is no damping.

The self-check is separate from the mass ledger. Send, signal and receive overflows are not added into one vehicle count. Passage through a true closure, a negative delay, or a broken offered-mass identity fails the run. Other over-capacity replay is `SERVICE_INCONSISTENT_ESTIMATE`. An approach backlog at or above 80% of jam storage raises `SPILLBACK_RISK`. The model still has no spillback.

## Fixtures

These run in the normal suite.

- Free-flow on two 27.648 s links arrives 55.296 s later. A trip that would arrive after midnight stays incomplete. An equal-time diamond keeps mass on both branches.
- An isolated 0.8 then 0.2 veh/s pulse into a 0.5 veh/s cap produces 972,000 veh·s. The same pulse into 0.7 veh/s produces 194,400. Restoring the cap restores the baseline. An initial backlog of 60 veh with demand 0.2 and cap 0.5 has area 6,000.
- One raw pass loads the downstream gate. Later passes remove that false load and rank raising the upstream cap above raising the starved downstream cap. A 0.3 veh/s stream joining after the first gate makes the downstream queue.
- Two movements share one receive cap. A signal held at zero serves nothing.
- A short link raises `SPILLBACK_RISK` and does not add delay relative to a long link with the same cap. A legal relief branch carries its free-flow share. C3 does not move extra mass onto it.
- Return credits from the helper never precede the arrival bin, a blocked outbound funds nothing, and mass past the last bin is not wrapped.

## Sensitivities

On M02, 300 s bins change metered exposure from 507,205 to 507,200 veh·s. K = 1, with every queue sampled, changes it from 507,205 to 507,375 veh·s (0.03%). Neither reverses a city action, because no city action was tested. K = 8 was not run. The full-scale outbound day already samples 8,280 of 13,125 queues at K = 4.

## Why this is not promising

The time target for the full-scale outbound estimate was 10 s, preferably 5 s. The run took 87 s and was slower than the LTM, so there is no speedup to report. The replay, not the path compile, is the cost.

On the nonbinding 25-block day the estimate invents about 5.6 s per leg. On the full-scale outbound day almost all of the LTM's extra vehicle-time is on-road storage (174.4 million veh·s on the road, 0.33 million in the source queue). C3's extra is a virtual queue (queue area 59.9 million veh·s). It cannot be read as occupancy, and it does not reproduce the storage delay. The metered replay also overshoots at least one signal bin by 18%, which is recorded as an inconsistent estimate rather than a grant.

M08 was not started. City counterfactuals were not started.

M07, both legs at scale 0.50, did not produce a metered day. Study compile took 45.5 s. Both the raw and the metered estimates stopped at the 120 s guard with zero fitted passes. The exposure left in that file is the free-flow replay already finished when the guard fired, equal to B0 at 88,486,214 veh·s. It is not a congested estimate and it is not a completed day. D did finish: 506 s, exposure 88,486,214, residual about 2e-7, queue vehicle-time about 0. The half-scale both-leg city is still nonbinding, as in Stage 6F.5A. This D sample is slower than that stage's 254 s. One sample, and the machine had already been busy. An earlier M07 attempt without a clock check inside the path walk was stopped by hand and is not a result.

## Next step

Do not build OD arrivals, returns, or accessibility on this estimate. Do not switch the production solver. Keep C3 as a labelled diagnostic if a later change makes the replay cheap enough to re-measure. Until then the LTM remains the engine that loads journeys.

## Reproduce

Unset `MEGABLOCK_BENCH` before the normal suite.

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --nologo --filter FullyQualifiedName~StrategicStudyTests.C3
$env:MEGABLOCK_BENCH = "1"
$env:MEGABLOCK_ROW = "C3M02"
$env:MEGABLOCK_RESULTS = "docs/traffic/validation/strategic/runs"
dotnet test tests/Megablock.Tests.csproj -c Release --nologo --filter FullyQualifiedName~StrategicC3Bench.Row
Remove-Item Env:MEGABLOCK_BENCH
```

`C3M05` is the full-scale outbound row. `C3M02B` is the 300 s bin. `C3M02K` is K = 1. `C3M07` is both legs at scale 0.50. Do not run two of these at once. Summaries are in `docs/traffic/validation/strategic/runs/`.
