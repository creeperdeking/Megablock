# LTM performance screen

The production solver is still the mixed multicommodity LTM at a 10 s cap. This note records the first screen. It is not a step-size decision and not a claim that the full city day has been remeasured.

Local tag `archive/traffic-ltm-pre-performance-p0` points at `86a9b6e1c26c449af2057348694cb9271e80575d`. The historical save hash `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F` is not in this repository. The recoverable frozen city remains `archive/traffic-ltm10-stage6e-reference:data/city.json`, SHA-256 `E99A1335EB04252AF10090A5D2A38924E766807551007690C3470963A17F6B94`.

Host for the new sample: Intel Core i5-10210U, 8 logical processors, Windows 10.0.26300. Release x64. One process. A one-link bin warms the JIT, then the timed day starts.

## 25-block endogenous day

`TrafficStudy.Small`, activity day, step cap 10 s, 144 bins. One sample of the production loop:

| Phase | Seconds |
|---|---:|
| Elapsed | 2.469 |
| Physics | 1.734 |
| Link budgets | 0.208 |
| Maturity | 0.163 |
| Grants | 0.470 |
| Commit | 0.893 |
| Activity schedule | 0.259 |
| Attribution | 0.403 |

Scheduled and arrived mass are both 3,332.9708128495067 vehicles. Residual is about 1e-12. Home completions and outbound arrivals are both 1,666.4854064247654. The day is not congested: end-of-run road stock is a rounding residue.

Transition applications: 7,276,304. Distinct recipient slots: 5,140,336. The unique ratio is 0.706, so most credits already have their own slot.

## Recipient coalescing

Folding several credits into one maturity admission, while splitting each credit exactly as a separate admission would, keeps the frozen 25-block outbound series hash. On the endogenous day above, commit moved from 0.893 s to 1.000 s and the elapsed day stayed at 2.46 s. The extra read of an existing record costs more than the repeated admissions it removes, because only about 30% of credits share a recipient. That change is not in the solver.

## Activity queue index

Replacing the waiting-list search with a dictionary, and then with an index stored on the account, reproduced the same arrivals, home completions and residual. Scheduling moved from 0.259 s to 0.32–0.42 s. On this 25-block day the queues are short enough that the search is cheaper than the index upkeep. That change is not in the solver either.

## Nominal step of 20 s

The production cap is now 20 s. `TimeGrid` still shortens it to the shortest open-link delay and to a divisor of the 600 s bin. On both networks below the shortest delay is 27.648 s, so the cap is the limit: 60 steps per bin at 10 s, and 30 at 20 s. The frozen 25-block outbound series remains an explicit 10 s run.

One Release sample of each pair, same host as the screen above. Setup is outside the elapsed time. The 208-block rows use the frozen city blob above, not the working-tree save.

| Network | Cap | Actual step | Elapsed | Physics | Road veh·s | Queue veh·s | Arrivals |
|---|---:|---:|---:|---:|---:|---:|---:|
| 25-block activity day | 10 s | 10 s | 3.542 | 2.536 | 488,534.339 | 0 | 3,332.97081285 |
| 25-block activity day | 20 s | 20 s | 2.646 | 1.877 | 488,534.351 | 0 | 3,332.97081164 |
| 208-block outbound | 10 s | 10 s | 89.497 | 88.402 | 174,397,942.242 | 329,570.645 | 218,629.48586222 |
| 208-block outbound | 20 s | 20 s | 41.579 | 40.969 | 173,052,672.595 | 625,746.765 | 218,629.48586224 |

The 25-block day is 1.34 times faster in elapsed time. Both legs still finish: home completions differ by about 10⁻⁶ vehicles, and road exposure differs by about 10⁻⁸ relative. Commit falls from 1.334 s to 0.959 s, less than twofold, because the activity work does not halve.

The 208-block outbound day is 2.15 times faster. Transition applications fall from 212,014,953 to 106,230,224. Combined road plus queue exposure is 0.60% lower at 20 s. Road exposure alone is 0.77% lower. External queue vehicle-seconds rise from 329,571 to 625,747, about 1.35 s more wait per offered vehicle. Residuals stay near 10⁻⁶ vehicles.

## 208-block activity day

Same frozen city, both legs, one sample each. Elapsed time excludes compile and run setup. The 10 s home total, 172,239.452, matches the earlier weekday record for this city.

| Cap | Elapsed | Physics | Schedule | Attribution | Home | Still on the network | Road veh·s | Queue veh·s |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 10 s | 805.39 | 451.27 | 219.04 | 132.06 | 172,239.452 | 46,388.0 | 905,438,943 | 299,617,355 |
| 20 s | 390.25 | 202.56 | 117.68 | 67.36 | 174,800.808 | 43,824.3 | 876,083,744 | 280,336,989 |

The activity day is 2.06 times faster. Physics is 2.23 times faster, and scheduling and attribution each fall by about half because they run once per step. Commit falls from 245.3 s to 111.4 s.

At 20 s, 2,561 more journeys are home by midnight, and about 2,564 fewer vehicle-equivalents are still queued or on a road. Scheduled mass is 506 vehicles higher because those extra arrivals fund return departures. Residuals stay near 10⁻¹⁰. Combined road plus queue exposure is 4.04% lower. Road exposure is 3.24% lower and queue exposure is 6.43% lower. On the outbound-only day the external queue integral moved the other way, so the queue total is step-sensitive even when the combined exposure stays within a few percent.
