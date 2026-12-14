# Dynamic day — performance work

December 2026. This describes the optimisation that followed `dynamic traffic implementation.md`. The traffic model is the same one. Routing, destination splits, demand, signal greens, the 5-second step, the 1e-15 roundoff cutoff, the warm-up day, BPR, and the static maps were left as they were. The player still presses **Run dynamic day** and still gets one warm-up weekday plus the recorded day, on the main thread.

The guide asked for four work packages, each measured before the next. The schedule, the cohort change, and the hot-loop cuts landed in one solver. There is still one production path. The existing dynamic tests are the regression check. A frozen copy of the old solver was not kept, so there is no cell-by-cell 1e-8 diff against the previous code. The tests that specify a number (home arrivals, diamond splits, a repeated run) still pass.

## 1. What got cheaper

Three costs used to be paid on every 5-second step.

**Idle tours.** `BuildSchedule` reads `ToWork`, `FromWork`, `Shopping`, and `ShoppingReturnFraction` once, at the start of the run. Each of the 144 clock bins keeps the tours whose share in that bin is above zero, and the vehicle slice `daily × fraction × dt / 600`. A step visits that list. A tour whose curve is zero in the current bin is not touched. Default curves are zero outside the commute and the shopping day, so night steps do almost no tour work. `TourVisits` counts the visits that remain.

**Returns that are not ready.** Credit is added only for tours on the current bin's credit list. A return is released only when that tour already has both parked vehicles and unpaid credit for the same key. The ready entries are processed in tour order, then key order. Vehicles that arrive during a step become eligible on the next step, because release still runs before the road update. That includes the case where the return profile is zero in the current bin and the credit was stored earlier. Shopping credit whose origin bin is before the start of the run is still a prior-day counter. It never becomes a vehicle.

**Packet identity.** A packet is still one tour, one leg, one next link, and one cohort.

| Leg | Cohort |
|---|---|
| Work outbound | The absolute day, `bin / 144` |
| Shopping outbound | The absolute departure bin |
| Either return | The constant `-1` |

Work parked stock uses the same day key. Taking parked vehicles matches that key exactly. Two work departures on Monday share one parked bucket and one return packet. A Tuesday departure stays separate. Shopping parked stock and shopping credit stay on the exact departure bin. Return packets of one tour merge across the bins that release them.

Distinct tours are not merged. A cell that carries many tours still holds one packet per tour.

## 2. What the hot loop does

Empty cells and empty queues are left out of the step. A cell is occupied when the previous step wrote a packet into it. Its receiving capacity is recomputed while it holds vehicles. When it empties, receiving is put back to the empty-cell value, so a later arrival still has somewhere to go.

An ordinary cell moves in one pass: each packet is split into the part that enters the next cell and the part that stays. The stop-line cell is unchanged. It still files a request, takes a signal grant, and keeps the remainder. Signal group numbers are cached by incoming link and next link. The fallback dictionary is reused across steps.

Packets are appended during the step and merged once, when the cell commits. The merge sorts by tour, leg, next link, and cohort, then adds duplicates. Sending and receiving still call `RoadFlow.SendingReceiving`. Those coefficients were not cached.

`DynamicReport` now also carries setup time, schedule time, return time, physics time, tour visits, and the peak packet counts. Peaks are sampled at the end of each 10-minute bin.

## 3. Tests

`DynamicDayTests`, `RoadFlowTests`, `IntersectionTests`, `TrafficDemandTests`, `TrafficSettingsTests`, and `VolumeDelayTests`: 43 passed.

Two new checks sit on the small corridor:

- A tour pinned to one departure bin and one return bin is visited `2 × stepsPerBin` times, not once per step of the day.
- Two work departures on the same day, 40% then 60%, both come home when the return credit is later. Visits are `3 × stepsPerBin`.

The long benchmarks return immediately unless `MEGABLOCK_BENCH` is `1`, so a normal test run stays short. With that variable set, the simulator also appends one line per bin to `%TEMP%\megablock-day-trace.txt`: absolute bin, seconds so far, occupied cells, peak road packets.

## 4. The 5×5 day

Same fixture as the earlier timing: 25 blocks, homes and jobs alternating at 400, shops of 2,000 in the centre block. 960 cells, 240 links, 5-second steps, 120 steps per 10 minutes, 17,280 steps, 1,666 scheduled vehicles. Scheduled stock and active stock match.

| | Earlier debug run | This debug run | This Release run |
|---|---:|---:|---:|
| Total | 83.0 s | 48.0 s | 19.2 s |
| Setup | — | 0.3 s | 0.5 s |
| Departures and returns | — | 0.7 s | 0.3 s |
| Road physics | — | 46.8 s | 18.7 s |
| Tour visits | every tour, every step | 1,310,400 | 1,310,400 |
| Peak packets on the road | — | 8,476 | 8,476 |

The 83 seconds was a debug test host, after the request buffers were already being reused (that version had been 128 seconds). It was not re-run in Release, so 83 against 19 mixes the solver change with the compiler. On the debug host the same fixture went from 83 seconds to 48. An intermediate debug run, after the schedule and the cohorts and before the one-pass cell move, was 45 seconds. The one-pass move did not improve the debug time.

On this fixture the remaining time is the road update. Schedule plus returns are under a second.

## 5. The Los Angeles save

Loaded from `data/` through `ProjectStore.Load`. 208 blocks, 1,792 links, 221 junctions, 7,168 cells, 5-second steps. Route compile produced 6,480 tours and left 5,893 trips unserviceable. Compile was 0.35 seconds and route compilation 1.09 seconds, in Release. Those unserviceable trips are the existing route compiler: a tour with no departure or no return is not loaded.

Three single bins, each 120 steps, cold, in Release:

| Bin | Time |
|---|---:|
| Midnight | 0.05 s |
| 07:00 | 28.6 s |
| 17:00 | 27.9 s |

A two-day run (`warmupDays: 1`) was started and stopped after the first morning bins. Bins 0 through 29, midnight to 05:00, took 0.11 seconds with the roads empty. Bin 30, 05:00, is the first default work bin and about 2% of work trips. It took 36 seconds and left 1.37 million packets on 6,080 cells. Bin 31 took another 54 seconds and the peak was 1.39 million packets.

That is the bottleneck. A busy cell holds one packet per tour present on it, and a tour spreads along the cells it has reached. The schedule skip cannot remove those packets, and the cohort merge cannot combine different tours. At the measured rate the morning rush is hours, so the two-day city run was not finished. A 30-second city day would need a different representation of who is on the road.

## 6. What a next cut would have to change

The model to keep is destination-faithful routing, the same signal service, the same cell physics, and the same return rules. The cost that dominates the city is the per-tour packet walking every occupied cell.

A follow-up that stores one bulk packet per link, next link, and leg, and keeps tour shares only where a vehicle enters, parks, or goes home, would attack that count. Merging tours inside a cell changes the packet list the stop line sees, so it needs its own regression on the diamond, the blocked branch, and conservation. This optimisation does not do that.

Known gaps from the implementation note are still open: a curve edit does not drop a finished day, a sink at a signal uses the through green, cells are not drawn, access queues are not marked, reported speed can exceed free-flow, and the warm-up day is one day rather than a proven periodic state. `Movement.Daily` is still the mixed-stream turn record, and dynamic routing is still the destination-faithful split.
