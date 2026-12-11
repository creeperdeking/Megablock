# Stage 6C result

11 December 2026. An outbound aggregate cell-transmission solver now sits beside the production per-tour day. The game still runs `DynamicDay.Run`. Nothing in this note is a full-day city time.

Measured on an Intel Core i5-10210U (1.60 GHz, 8 logical processors), 16 GB RAM, Windows 10.0.26300, .NET 8.0.34, Release, no debugger. The parity solver is commit `b3c4f29`. The timings below include the two hot-loop edits that followed it: the per-step cell sort is gone, and the fallback junction flags are reused. Those edits are in the result commit.

## What was added

`PhysicalRunInput.Compile` builds one injection schedule, one signal table, and link-local commodity slots. A commodity is a destination block, a purpose, a leg, and the committed next link (or the sink). `AggregateRun` moves those stocks with the same sending, receiving, signal, and receiver rules as the day solver. `DynamicDay.MatchedReference` plays the same schedule through the per-tour engine with return release turned off. Both stay on fractional vehicles. A positive stock at or below 1e-8 is dropped and counted as roundoff.

The production path is unchanged when no matched binding is supplied. Static maps, `Movement.Daily`, BPR, and the run button were not touched.

## Gates

| Gate | Result |
|---|---|
| 6C.1 Indexed compiler | Pass |
| 6C.2 Physical parity | Pass |
| 6C.3 Metropolitan prefix | Partial. Record reduction and integration speedup pass. The 1 s busy bin and the 5 s 25-block day do not. |
| 6C.4 Coarser cells | No coarser setting is adopted. R0 stays the aggregate configuration. |

## 6C.1

The Los Angeles save compiles to 208 blocks, 221 junctions, 1,792 links, 7,168 cells, 6,480 tours, and 218,629.5 served vehicles per day. Unserviceable mass is 5,892.8. Policy rejection, zero-road mass, and intrablock mass are zero on that save. Indexed storage is 140,840 cell slots, 35,210 link commodities, 64,931 transitions, and 15.1 MB estimated, against a 512 MB ceiling. Setup is 2.4 s.

On the same save, replaying the shared policy onto the compiled routes gives zero lost vehicles. Work, shop, and return link totals match the static pour with absolute error 0 (bases 2,206,255, 994,201, and 3,200,456). Outbound and return choice tables match the policy: no support changes and no shifts above 1e-9, only exact ties and sub-1e-9 noise. Route compile 1.92 s, policy compile 0.24 s.

The 5×5 outbound day uses 960 cells, 240 links, 128 tours, 1,666.5 served vehicles, 3,840 slots, and 1.5 MB.

## 6C.2

Fourteen fixture tests pass, including the diamond splits, the blocked branch, the shared receiver (2 and 2 into an empty receiving capacity of 4), signal budgets (through 2, left 0.5), missing-phase fallback, the jam, and conservation at every R0–R5 step size on the uniform corridor.

One signal cell is 50 m, so it stores 14 vehicles. The budget fixture seeds 7 and 7, which fills that storage, instead of 10 and 10. The grants are still 2 and 0.5. A one-bin journey does not empty the road: the vehicles offered in the last few steps are still in transit, and the tests check that tail against the reference.

The strict stock tolerance holds for every bin of the 5×5 outbound day and for every bin of the Los Angeles prefix, including link totals at 05:10 and 05:20. The largest gap on both runs is 0. Fallback counts match (9,360 on the 5×5 day, 0 on the prefix). The 5×5 day ends with 1,666.485 arrivals, an empty road, and an empty queue on both solvers.

## 6C.3

Prefix is bins 0–31, 00:00–05:20, cold, outbound only, dt = 5 s, 120 steps per bin. The matched reference finished all 32 bins.

| | Reference | Aggregate |
|---|---:|---:|
| Prefix wall | 77.3 s | 3.2–4.0 s |
| Prefix physics | 74.3 s | 2.41, 3.15, 3.91 s (median 3.15 s) |
| Bin 30 road records | 1,370,354 packets | 80,448 stocks |
| Bin 31 road records | 1,393,556 packets | 80,448 stocks |
| Peak | 1,393,556 at a bin end | 80,448 at a step end |
| Scheduled by 05:20 | 917.907 | same |
| Arrivals / road / queue | 595.080 / 322.828 / 0 | same |
| Max conservation residual | | 2.7e-10 |

Record reduction is 17.03× at bin 30 and 17.32× at bin 31. Those packet counts are the historical ones; the 80,448 denominator is now measured, not assumed. Integration speedup against the median is 74.3 / 3.15 = 23.6×. The three candidate physics times were taken in the same process as the reference, so 23.6× is the conservative figure. A later fresh process ran the same prefix in 1.90 s of physics.

The instrumented candidate spent 2.06 s on bin 30 and 1.95 s on bin 31. Bins 0–29 are each under 0.01 s. The 1 s busy-bin aim is missed. The 80,448 stocks hold 323 vehicles, so most of them are tails above the 1e-15 cutoff rather than congested cells.

The clean candidate run allocated 19.8 MB and triggered no GC. Estimated solver arrays are 15.1 MB. Process working set after that run was 461 MB; that process had already held the reference packets, so it is not the solver's own footprint. A fresh R0 process sat at 253 MB.

### 25-block day

Outbound only, 17,280 steps. This is not the historical 19.2 s figure, which included returns.

| | Reference | Aggregate |
|---|---:|---:|
| Wall | 7.50 s | 6.12 s and 6.01 s |
| Physics | 7.08 s | 6.45, 6.06, 5.94 s (median 6.06 s) |
| Peak road records | 7,840 | 3,840 (every slot) |
| Setup | | 0.27 s |

The day finishes in about 6.1 s, outside the 5 s aim. The speedup is only about 1.2× because the small network fills every aggregate slot. That run allocated 65 MB process-wide and had 20 generation-0 collections.

## 6C.4

Production defaults stay on the per-tour solver and on 100 m / 5 s. The aggregate was re-run at six resolutions. On bins 0–31 the queue is empty and every resolution agrees with R0 to well under 0.1% on arrivals and on road stock. That window cannot support a coarser default.

A separate morning, bins 0–53 (00:00–09:00), is long enough for a queue. It was compared inside the aggregate only. The per-tour reference was not run through the rush.

| | R0 (100 m, 5 s) | R3 (200 m, 13.64 s) | R5 (400 m, 27.27 s) |
|---|---:|---:|---:|
| Cells | 7,168 | 3,584 | 1,792 |
| Steps per bin | 120 | 44 | 22 |
| Morning wall | 29.3 s | 6.1 s | 1.95 s |
| Morning physics | 28.7 s | 5.94 s | 1.89 s |
| Slowest bin | 2.28 s | 0.46 s | 0.13 s |
| Arrivals | 103,541.8 | 105,441.3 (+1.83%) | 107,047.6 (+3.39%) |
| Road + queue | 20,442.9 | 18,543.4 (−9.3%) | 16,937.1 (−17.1%) |
| Road vehicle-seconds | 88,154,514 | 84,646,594 (−4.0%) | 81,771,128 (−7.2%) |
| Queue vehicle-seconds | 838,880 | 2,041,609 (2.4×) | 3,852,584 (4.6×) |
| Residual | −4.7e-7 | −5.2e-8 | 1.1e-7 |

R3 and R5 both miss the 1% journey band. Road-plus-queue vehicle-hours stay inside 5% (R3 −2.6%, R5 −3.8%), but that sum hides a shift from moving time into queue time. Queue vehicle-seconds are 2.4× at R3 and 4.6× at R5. No coarser resolution is accepted. R0 remains available for the aggregate; it is not the production default, because returns are still unaccounted.

The short-link unit test still forces a smaller step, and a link under 1 m is still rejected. On this city the coarser caps did take effect: R1 runs at 6.897 s, R3 at 13.636 s, R5 at 27.273 s.

### R1 through 09:00

Same cells as R0, 87 steps per bin, dt = 6.897 s. Wall 20.5 s, physics 20.0 s, slowest bin 1.21 s. Against the R0 morning: arrivals 103,551.9 versus 103,541.8 (+0.01%), road stock 20,219 versus 20,268, queue 213 versus 175. Road vehicle-seconds agree to 0.1%. Queue vehicle-seconds are 1.36× (1,140,303 versus 838,880). The road-stock histogram matches R0 at 05:20 and 07:00 and stays within a few stocks of it at 08:00 and 09:00.

### Stock sizes

Positive road stocks, R0. R1 matches these bands until the queue forms. A stock has to exceed 1e-15 to stay.

| At | Stocks | Vehicles | What holds the mass |
|---|---:|---:|---|
| 05:20 | 80,448 | 322.8 | Nothing is below 1e-4. 31,872 stocks of at most 0.001 hold 15.5 vehicles. 41,228 stocks between 0.001 and 0.01 hold 136. 7,300 stocks between 0.01 and 0.1 hold 166. Largest stock 0.14. |
| 08:00 | 80,448 | 9,810.7 | Stocks of at most 0.01 are 19,679 records and 108 vehicles. The mass is 3,964 vehicles in the 0.1–1 band and 4,095 in the 1–10 band. Three stocks exceed 10; the largest is 14.3. |
| 09:00 | 140,840 | 20,267.8 | Every allocated slot is positive. 70,026 stocks of at most 0.01 hold 183 vehicles. 4,844 stocks between 1 and 10 hold 12,315. Eighteen stocks exceed 10; the largest is 15.0. |
| 17:00 | 140,660 | 763.5 | 80,268 stocks are at most 1e-12 and sum to nothing measurable. |
| 24:00 | 139,918 | under 0.001 | 120,721 are at most 1e-12 and 19,188 are at most 1e-9. The reported road total is 0. |

The 80,448 records at 05:20 are small shares, not underflow. The underflow shows up after the peak, once a stock has drained below 1e-12 and the 1e-15 cleanup has not removed it. Queues stay empty until 08:00. At 09:00 the queue is 1,971 stocks and 175 vehicles, largest 2.4.

### One outbound day

R0, all 144 bins, returns left out. Setup 1.73 s, schedule 4.05 s, physics 244.1 s, wall 248.5 s. All 218,629.486 served vehicles arrive. The reported road and queue are empty. Roundoff is 2.5e-7 and the conservation residual is −2.0e-6. Peak live stocks 140,840. Process working set 279 MB.

Bins 30–41 (05:00–07:00) take 1.0–1.8 s. From 08:20 to 11:00 many bins take 3–5 s. The slowest is 5.02 s, ending at 09:40. That is the full allocated table with real mass in it, not the 05:20 tail. There is no evening return wave in this run.

## Left as they are

Return trips are not released by the aggregate. A return in a fixture is an exogenous offer. There is no arrival attribution back to homes, no LTM, and no change to the button.
