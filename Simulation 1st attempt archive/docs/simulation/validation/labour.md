# Coordinated hiring and reservation wages

[Handbook](../README.md) · [Employment](../systems/employment.md) · [10D diagnostics](commute-diagnostics.md) · [Test contracts](../../traffic/validation/scenarios.json)

See [GP-142](turn-profile.md) for the follow-up on unresolved workers and metropolitan runtime.

## What changes in a turn

**10E** addresses the rebound after many workers leave a congested corridor at once. For each direction of each road and turn, compare the observed delay estimate with the updated expectation. A gap up to 60 seconds permits a full step on a previously stable route. Larger gaps reduce the step to at most 60 divided by the absolute gap in seconds. On repeated surprises multiply the previous step by 0.75 and take the smaller result, with a floor of 0.005. On quiet rounds recover by dividing by 0.75 up to one. These numerical choices need further testing.

The route trees propagate the smallest step along relevant direct and alternate paths. This slows the usual half-step toward a cheaper route. Hiring uses the smaller directional response across the two legs. It slows voluntary turnover and growth above previous accepted quantities. If the daily budget rules out a split, the cheapest complete route still takes precedence. Eligibility losses and mandatory cuts apply immediately. This coordinates the speed of adjustment, without reserving road capacity or adding time to the trip.

One extra capacity allocation can fill returned positions on fully responsive routes. Deferred hires count gross proposed quantities across qualification tiers. A candidate can still secure another job. Unresolved workers are reported separately after all tiers and prevent premature settlement. A low final cost error alone cannot settle a turn.

**10F** gives workers a reason to decline every offer. Each home has a typical daily wage for each of the five worker skills. The benchmark averages gross opening pay for jobs requiring that skill within the starting travel budget, weighted by parking-adjusted positions and the existing office access decay. It falls back to the skill's base pay when none are accessible. The reference stays fixed throughout the solve.

For each eligible offer, deduct the time value of the expected combined daily trip from offered pay for comparison only. Divide by the local reference for the worker's own skill. Willingness increases linearly from zero at 85% to everyone at 100%. The trip still has to fit within 5,400 seconds. A very highly qualified worker can turn down an unskilled vacancy even next door. This is a strong assumption given the gaps in the game's skill pay scale.

At each skill requirement, applicants are capped at the share willing to take the best eligible offer. After competition, check the actual offers from lowest net pay upward. The least selective workers accept first within each skill. Subtract previous hires when considering lower tiers. Return any excess offers to vacancies before payroll, retail staffing, traffic and next-round retention. The bounded pass can miss a better combination. Skill payroll uses actual accepted quantities. The behaviour histogram still approximates the destination mix within each home and job tier.

The pay count in the panel is the subset of unmatched workers for whom even the best feasible offer was too low. It excludes residents without any reachable compatible offer. Unmatched residents can search again and remain subject to ordinary housing decisions. A proposed move or priority job still requires fresh hiring next turn. No pay decision authorises a worker departure. Neither model changes archived results or awards physical activity credits.

## One million residents

GP-133 and GP-136 compare opening the second interchange with leaving it closed on the same 200-block layout. Both use the developing fractional spillback model with adaptive routes, shopping feedback and the daily budget. The 10D rows come from saved results on the same input hashes. They were not rerun. Both changes were enabled together, so differences cannot be attributed to either change alone.

| Run | Rounds | Hired | Below 90 min | West residents below 90 min | Unserved visits | Mean daily minutes | Mean absolute error |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 10D divided | 8 | 347,143 | 347,143 | 100,000 | 22,835 | 19.9 | 19.6 s |
| 10D connected | 30 | 359,595 | 350,332 | 103,241 | 0 | 23.8 | 110.0 s |
| 10E/F divided | 30 | 346,141 | 346,141 | 100,000 | 22,357 | 20.1 | 17.7 s |
| 10E/F connected | 30 | 349,073 | 349,073 | 104,167 | 0 | 17.0 | 20.0 s |

**Neither new arm settled.** The divided arm previously settled. Its employment was nearly constant, but delay varied by 9.8% in the final window against a 5% review limit. The connected arm had 25,881 unresolved workers, 119,331 unmatched including 18,749 below reservation pay, and a 31.1% delay spread. Its final average commute is well below the 40–75 minute review range. No simulation objective forces a one-hour mean.

| Connected round | West to east hires | Western hires below 90 min | City above 90 min | Unresolved workers |
| ---: | ---: | ---: | ---: | ---: |
| 26 | 9,680 | 100,109 | 112 | 106,741 |
| 27 | 11,446 | 98,303 | 6,095 | 103,495 |
| 28 | 9,708 | 103,359 | 7 | 34,483 |
| 29 | 11,915 | 98,966 | 6,973 | 98,713 |
| 30 | 9,382 | 104,167 | 0 | 25,881 |

The sum of over-budget estimates across these rounds fell from 38,257 to 13,187. These are repeated observations. The sign of the western benefit changed twice in each direction. The final connected result gained about 2,933 under-budget jobs versus the new divided arm but lost 1,259 versus the earlier connected run. The next investigation should distinguish real shortage from proposals left unresolved by the shared response and the limited refill. Keep the final independent check and evaluate affected residents across the whole window.

## Metropolitan startup

GP-141 ran the connected 2,000-block city of ten million through one updated assignment and its reprice. **Startup alone took 196.6 seconds** against a 180-second review target for a whole turn. The 10D trace recorded 156.8 seconds at the equivalent checkpoint. These are single local observations. The new probe allocated 4,221 MB on the calling thread, with peak process working set of 1,991 MB. The run deliberately cancelled before a second update, verified the opening hash and did not commit.

At this early step there were 2,687,997 hires, 1,483,479 unmatched workers including 682,382 below reservation pay, and 771,379 unresolved workers. The model left 832,144 visits unserved. Estimated overnight remainder was 45,079 vehicles, comprising 39,425 queued and 5,653 held before entry, with components rounded independently. Deferred gate offers and metering residual were zero. Maximum service excess was below 5e-12. These startup counts are unsuitable for judging a final city or measuring the highway effect at this scale. Full metropolitan convergence and empirical calibration remain unmeasured for 1.1.

## Measurement and reproduction

Release .NET build in the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Simulation parameters 1.1.0, SHA-256 `8A74CB0CD75542B200285FEA19119B0588CAAF81A1FB09F1F189AEF128FABB04`. Demographic schedule SHA-256 `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774`. The two district opening hashes and connected metropolitan hash match the [GP-133 inputs](decision-stability.md#measurement-and-reproduction). Ten-minute bins, two-year planning turns, one thread per solve, no physical vehicle loading. No player saves.

The first measured district pair took 28.4 s connected and 14.2 s divided, excluding 10.8 and 3.2 s of observer work. Snapshot through in-memory commit includes preparation, feedback, review and development. Calling-thread allocations excluding observation were 782 and 773 MB. Peak process working set was 376 MB. Both arms finished with less than 1e-8 queued, zero held, zero deferred gate offers and zero metering residual. Maximum measured service excess was below 8e-12. GP-141 times snapshot through the first updated assignment observer, excluding report writing and cancellation.

After simplifying how refill results are merged, a second pair reproduced both opening hashes, all 60 feedback records apart from timing, both independent reviews and both growth summaries exactly. The repeat took 16.1 and 8.3 seconds excluding observation, allocating 763 MB per arm with a 355 MB peak working set. The large timing spread limits performance comparisons. GP-141 ran once before that allocation cleanup.

Run LabourTests and TurnHistoryTests.LabourHistory without benchmark flags. To reproduce the measured scopes, set MEGABLOCK_RESULTS to an empty scratch directory and run the following in a fresh PowerShell session from the repository root.

```powershell
$env:MEGABLOCK_BENCH='1'
$dotnet='C:/Program Files/dotnet/dotnet.exe'
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.DistrictDecision
& $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.MetropolitanStart
```

See the round and final JSON files under district and the partial report in metro-start.json. The two budget overrides in the historical 10D experiments are outside this run.
