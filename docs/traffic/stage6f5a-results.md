# Stage 6F.5A result

Exogenous city loading of the point-queue loader (C) is **performance limited** at full scale. The production engine stays the mixed multicommodity LTM (D). This stage did not measure which resources bind, and it did not start 6F.5B, 6F.5C, or 6F.6.

Host: Intel Core i5-10210U, 4 cores / 8 logical, Windows 10.0.26300, .NET 8. Release x64, one process. Warmup is a 2-link point-queue load and a 2-bin LTM, outside the row timers. Compile time is recorded separately and is not charged to one engine.

## 1. Recommendation

`PERFORMANCE_LIMITED`, mixed by row.

Completed free-flow rows are computationally feasible. On those rows D matches the free-flow profile (B0), and C finishes the day faster than D while holding a virtual queue D does not. Full-scale outbound C conserves mass and then hits the predeclared 300 s loading guard at 07:11, before 09:00, once virtual queues appear. That is not a completed metropolitan day and not a speedup.

Causality stays `NOT_MEASURED`. Queues in C are `VIRTUAL_QUEUE` / `NO_SPILLBACK`. Offers are exogenous. Neither engine pays activity credits.

## 2. Revisions before the retained scores

The loaded 208-block city is the blob `archive/traffic-ltm10-stage6e-reference:data/city.json`. Its SHA-256 is `E99A1335EB04252AF10090A5D2A38924E766807551007690C3470963A17F6B94`. The retained manifest hash `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F` is not in the working tree, the map catalog, or that tag. The compiled network still matches the retained city: 1,792 links, 35,210 outbound slots, 13,125 queues, 221 junctions, served 218,629.486 vehicles. The dirty working-tree save was not used and was not rewritten.

Four corrections were made after the first full-scale attempt, before the retained scores below. The service law was not retuned to chase LTM.

- The setup stopwatch was left running, so setup plus loading double-counted wall time and the 300 s guard fired at about 150 s. Setup and loading now each have their own 300 s guard.
- Every timestamp scanned every slot and source to find the touched keys. Those keys are marked when the event is applied. Grants are unchanged.
- A queue whose drain span was under 1e-8 s was deleted while its grant stayed in place, so later spans invented flow from an empty queue. The fixture loader reallocates after that deletion. The city loader now does the same and clamps the empty grant back to the arrival rate. The first full-scale attempt, stopped early by the clock bug, had created 26.3 vehicles and a negative stock by 07:08. After this correction the same boundary conserved.
- Offered and arrived totals were plain sums. Once the running total was large, small additions were lost and the 07:10 residual was 2.6e-5 veh, above `max(1e-7, 1e-10·offered)`. Compensated summation fixed the accumulator. Stocks were already updated per key. The retained M05 residual is 8.0e-10.

The mix stays event-driven and is refreshed at every committed timestamp. It is not a 600 s freeze. Shopping returns use `ShoppingReturnFraction`. Wrapped early-step ShopBack mass was 0 on every both-leg row. Return offers that cannot be routed are rejected; none were.

## 3. Matrix

Rows are one fresh process each, on the final code. M08 was not started: M05 already exhausted the same 300 s loading guard at the onset of congestion, and M08 adds the return legs (237,498 slots against 35,210). A prefix is not a full pass. Full-scale C did not complete, so the three-repeat timing sample was not taken.

| Row | Mode | Scale | B0 | C | D | C load (s) | D load (s) | D/C |
|---|---|---:|---|---|---|---:|---:|---:|
| M01 | Outbound | 1.00 | Completed | Completed | Completed | 0.212 | 0.979 | 4.6 |
| M02 | Both legs | 1.00 | Completed | Completed | Completed | 0.186 | 1.702 | 9.2 |
| M03 | Outbound | 0.25 | Completed | Completed | Completed | 2.490 | 29.673 | 11.9 |
| M04 | Outbound | 0.50 | Completed | Completed | Completed | 2.879 | 30.970 | 10.8 |
| M05 | Outbound | 1.00 | Completed | Aborted at 300 s | Completed | 300.001 | 33.616 | not measured |
| M06 | Both legs | 0.25 | Completed | Completed | Completed | 13.844 | 260.100 | 18.8 |
| M07 | Both legs | 0.50 | Completed | Completed | Completed | 15.162 | 253.659 | 16.7 |
| M08 | Both legs | 1.00 | Not run | Not run | Not run |  |  |  |

Compile, not included above: about 0.4 s on the 25-block city, 2.5–2.7 s for outbound 208-block, and 25–28 s for both-leg 208-block. Both-leg compile builds the return offers. Rejected returns: 0. Wrapped ShopBack: 0.

M01 and M02 are short enough that process startup is a large part of the ratio. The stable completed city ratios are the 208-block rows.

## 4. Exposure and completion

B0 is free-flow exposure. D exposure is road vehicle-seconds plus source-queue vehicle-seconds. C exposure is transit plus virtual queue plus source queue. C's excess over B0 is virtual wait, not completed-trip delay, and not a spillback delay.

| Row | Offered (veh) | C arrived | C cutoff | C exposure | B0 exposure | D exposure | D queue veh·s |
|---|---:|---:|---:|---:|---:|---:|---:|
| M01 | 1,666.5 | 1,666.2 | 86,400 | 250,738 | 244,267 | 244,267 | 0 |
| M02 | 3,333.0 | 3,331.2 | 86,400 | 508,885 | 488,534 | 488,534 | 0 |
| M03 | 54,657.4 | 54,657.2 | 86,400 | 22,123,484 | 22,121,554 | 22,121,554 | 0 |
| M04 | 109,314.7 | 109,314.4 | 86,400 | 44,246,969 | 44,243,107 | 44,243,107 | 0 |
| M05 | 218,629.5 full; 34,422 by cutoff | 28,718 | 25,893 s | 13,030,597 partial | 88,486,214 full | 174,727,513 full | 329,571 |
| M06 | 109,314.7 | 109,243.7 | 86,400 | 44,736,967 | 44,243,107 | 44,243,107 | 0 |
| M07 | 218,629.5 | 218,487.4 | 86,400 | 89,473,934 | 88,486,214 | 88,486,214 | 0 |

On M01–M04, M06, and M07, D matches B0 and records no source-queue vehicle-seconds. Those days are nonbinding for LTM. C still finishes with vehicles in virtual queues: 0.26 and 1.76 on the 25-block rows, 0.18 and 0.37 on outbound M03/M04, and 71.04 and 142.08 on M06/M07. The both-leg hold and the exposure gap both double from scale 0.25 to 0.50. The gap is about 4.5 s per offered leg (493,860 veh·s on M06, 987,719 veh·s on M07). Outbound M03/M04 are much closer to B0 (about 0.04 s per offered vehicle).

M05 is the congested outbound day. D's full-day exposure is 1.97× B0. Almost all of that extra is on-road vehicle-seconds (174,397,942), not the source queue (329,571). C reached 25,893 s (07:11:33), had not reached 09:00, and still held 323 vehicles in virtual queues. Its partial exposure is not a full-day ratio and is not compared with D's midnight total. Residual at the abort was 8.0e-10. No negative stock.

No completed row created a negative stock. Residuals on completed C runs are below 2e-10. Recorded dust removal (`created`) stays under 3e-6 veh and is inside the residual.

## 5. Events and the guard

| Row | Popped events | Timestamps | Allocations | Fast commits | Slowest bin (s) |
|---|---:|---:|---:|---:|---:|
| M01 | 28,680 | 802 | 334 | 68 |  |
| M03 | 3,138,023 | 1,374 | 922 | 434 |  |
| M04 | 3,138,247 | 1,415 | 962 | 434 |  |
| M05 | 12,256,462 | 635,165 | 258,830 | 46 | bin 42, 65.2 |
| M06 | 9,476,457 | 1,340 | 930 | 382 |  |
| M07 | 9,476,474 | 1,340 | 930 | 382 |  |

Free-flow city rows have about 1,400 timestamps in the day. M05 jumps to 635,165 timestamps and 12.3 million popped events by 07:11, with the slowest completed bin at 65 s. Indexed state peaked at 340 MiB of the 512 MiB guard. Working set peaked at 262 MiB of the 1,536 MiB guard. The event count stayed under 100 million. The abort is wall time, not memory and not a stalled timestamp.

M06/M07 pop about 9.5 million events and still finish in about 15 s, because those events share 1,340 timestamps. The cost appears when congestion splits the day into hundreds of thousands of distinct drain times and the closure allocation runs on each one.

The review flag (120 s) was hit only on M05.

## 6. What this does not identify

D is nonbinding through half-scale both-leg demand and is congested at full-scale outbound. C's extra exposure on the nonbinding rows is its own signal and point-queue discipline, including vehicles still queued at midnight. That is not evidence that the same links are the LTM bottleneck. Junctions are not causes. 6F.5B still has to name binding resources from D without changing grants. 6F.5C still has to test an intervention. Nothing here transfers beyond this Uniform city.

## 7. Regression and GP-S08

The normal Release suite, with `MEGABLOCK_BENCH` unset, passed 352 tests, skipped 10, and failed none. The skip list includes the opt-in metropolitan row. Before this stage the suite was 348 passed and 9 skipped. The four new always-on checks are the small shared-input fixtures. GP-S08 is `CHARACTERIZATION`: exogenous loading was measured, the full-scale row is performance limited, and `metropolitanCausality` remains `NOT_MEASURED`. GP-S05, GP-S06, and GP-S09 are unchanged. No `cityDelayError` was written. The game project builds with the .NET SDK. LTM physics, the production UI, and the CTM archive were not changed.

## 8. What not to start

Do not switch the production solver. Do not treat the completed-row speedups as a full-day metropolitan ratio. Do not start 6F.5B, 6F.5C, or 6F.6 from this result alone. A later performance pass would have to cut distinct drain times or the full-closure allocation during congestion without changing the service law. Adding spillback, coarser delays, or demand pruning was out of scope and was not done.
