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

## Not yet measured

The 208-block endogenous day was not rerun. Its historical median, 1,153.02 s on an earlier revision, is not a denominator for these samples. Outbound-only and half-scale city runs are also still open. A scheduling rewrite needs a profile of that city day first: the 25-block queues do not show the search cost seen in the older full-day profile.
