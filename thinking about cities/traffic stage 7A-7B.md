# Stage 7A–7B result

11 December 2026. A scalar link-transmission model now sits beside the cell model. It is a headless experiment on homogeneous links and one-in/one-out corridors. The game still runs `DynamicDay.Run`. Nothing here is a multicommodity city time, and nothing here replaces the aggregate cell solver.

The Stage 6C baseline, including the \(10^{-8}\) stock cleanup, is commit `21e0dca`. The single-link model is commit `0f3648e`. The corridor tests, the comparison, and this note are commit `9c82263`.

## Hardware and commands

Same machine as the Stage 6C runs: Intel Core i5-10210U (Family 6 Model 142, 8 logical processors), 17,007,267,840 bytes of RAM, Windows 10.0.26300, .NET 8.0.34. Benchmarks are Release, no debugger. Unit tests are Debug.

```powershell
& "C:\Program Files\dotnet\dotnet.exe" test "tests\Megablock.Tests.csproj" --nologo --filter "FullyQualifiedName~LinkTransmissionTests|FullyQualifiedName~ScalarLtmRunTests"
$env:MEGABLOCK_BENCH = "1"
& "C:\Program Files\dotnet\dotnet.exe" test "tests\Megablock.Tests.csproj" -c Release --nologo --filter "FullyQualifiedName~ScalarLtmBenchTests"
```

Notes from the benchmark processes are `megablock-7ab-bench-small.txt`, `megablock-7ab-bench-city.txt`, and `megablock-7ab-bench-wide.txt` under the temp directory. The comparison lines are `megablock-7ab-compare.txt`.

## What was added

`LinkDiagram` builds a triangular fundamental diagram. Free-flow speed, jam density, and running capacity stay as they are. The backward wave is derived so the triangle peaks at that capacity. When the inputs are already triangular, the supplied wave is kept. A permanently closed link is a separate case: no wave, no storage, no flow.

`CumulativeHistory` reads a delayed cumulative count by linear interpolation on the fixed grid. The delay used by the runner is \(\tau / dt - 1\), so the sample falls on \(t + dt - \tau\). A fraction within \(10^{-9}\) of an integer is an exact tick. The ring keeps \(\lceil \max(\tau_F, \tau_B) / dt \rceil + 2\) entries per link, with the step number stored beside each value. The full array remains the test oracle.

`ScalarLtmEngine` steps every link from committed history, then applies source, connector, and sink grants, then writes the new cumulative counts. A connector has no storage. Its transfer is the minimum of upstream sending, downstream receiving, and a prescribed cap. Merges, diverges, and cycles are rejected.

## Fundamental diagram

For a 384 m boulevard the production cell model is unchanged: wave 5 m/s, capacity 1 veh/s, jam density 0.28 veh/m. Its uncapped triangular peak is 1.029411765 veh/s. The prototype uses the same speed, density, and capacity, and a derived wave of 4.807692308 m/s.

| Quantity | Legacy cell model | Prototype triangle |
|---|---:|---:|
| Free-flow speed | 13.888888889 m/s | same |
| Jam density | 0.28 veh/m | same |
| Capacity | 1 veh/s | 1 veh/s |
| Backward wave | 5 m/s | 4.807692308 m/s |
| Critical density | 0.072 veh/m | 0.072 veh/m |
| Storage on 384 m | 107.52 veh | 107.52 veh |
| Forward delay | 27.648 s | 27.648 s |
| Backward delay | 76.8 s | 79.872 s |

The shortest boulevard delay is the forward one, 27.648 s. A 5 s cap therefore stays at 5 s (120 steps per 10 minutes). Caps of 10, 15, 20, and 25 s are achieved exactly, because each is below 27.648 s and divides 600 s. A 50 m boulevard connector has a forward delay of 3.6 s, so a 20 s request becomes \(600/167\) s (3.5928 s). The short link is kept. It is not dropped and it does not inherit the longer link's step.

## Gates

| Gate | Result |
|---|---|
| 7A.1 Link parameters and time grid | Pass |
| 7A.2 Cumulative histories | Pass |
| 7A.3 Single-link analytics | Pass |
| 7B.1 Simultaneous one-in/one-out updates | Pass |
| 7B.2 Corridor analytics and spillback | Pass |
| 7B.3 Comparison and scalar performance | Partial. The analytical and conservation checks pass. The 2× speed target against a four-cell corridor does not. |

Fifteen single-link tests and ten corridor tests pass. The analytical tolerance on the aligned fixtures is \(10^{-9}\) vehicles. A positive stock is not deleted. There is no packet cleanup in this solver.

## 7A. Single link

The reference triangle is 100 m, 10 m/s, 5 m/s, 0.30 veh/m, 1 veh/s, storage 30, delays 10 s and 20 s, step 5 s. Empty sending is 0 and empty receiving is 5. A 0.5 veh/s pulse over [0, 20] s exits exactly 10 s later: at 10 s the link holds 5, at 20 s it holds 5 with 5 already gone, at 30 s it is empty. Road vehicle-time is 100 vehicle-seconds, which is 10 vehicles times the 10 s delay. The source-queue integral is 50 vehicle-seconds because the measurement, matching the cell model, counts a step's offer before it enters.

A 2 veh/s offer is admitted at 5 vehicles per step. At 20 s the cumulative entry is 20, the queue is 20, and the exit is 10. The queue is empty at 40 s and all 40 vehicles have arrived at 50 s. No step admits or discharges more than 5.

Against a closed exit the link fills to 30 at 30 s and then refuses further entry. Reopening at 40 s discharges 5 vehicles over [40, 45] s. The upstream end accepts nothing until [60, 65] s, one backward delay later. A finite load of 30 vehicles, held until 40 s, is empty at 70 s and stays empty.

On the 384 m boulevard, a 0.5 veh/s pulse over [0, 60] s exits as the exact delayed cumulative at every grid point for steps of 5, 10, 15, and 20 s. Those breakpoints sit on the grid. At 5 s the exit at 30 s is 1.176 vehicles, and all 30 have arrived by 90 s. At 25 s the offer ends at 60 s, inside a step. The grid still integrates the offer exactly, but the straight line between grid counts smooths that kink, so the exit at 100 s is 29.4704 rather than 30. The missing 0.53 vehicles leave on the next step. By 150 s the exit is 30 and the link is empty. The difference at every grid point stays within half a vehicle-step of inflow.

A closed link with a 20-vehicle offer stores nothing and leaves all 20 in the source queue. Zero length, a length of 1 m or less, a non-finite speed, a capacity that is not the triangle peak, a zero step, and a characteristic time below \(10^{-4}\) s are rejected. The too-small link is not removed from the network.

The ring matches the full history on exact and fractional delays, through more than 100 wraps, including a closure, a long idle period at a flat cumulative count, and a second pulse. A 10,000 s stream at capacity stays at an inventory of 10, never above the storage of 30, and both counts are nondecreasing. The largest residual on these fixtures is inside \(\max(10^{-7}, 10^{-10} \times \text{offered})\). Guard hits on the empty link are 0.

## 7B. Corridors

Two links carry the same pulse at a 20 s delay. At 20 s each link holds 5, and the sink has not yet discharged. All 10 arrive by 40 s. Five links take 50 s; the pulse is complete at 70 s. Reversing the node order does not change any cumulative count.

With a sink cap of 0.5 veh/s, the downstream link's receiving flow is still a full vehicle per second at 35 s and falls on [40, 45] s. The source first queues on [60, 65] s. At 40 s the downstream link holds 20 vehicles, below its storage of 30. At 100 s the counts are upstream entry 80, transfer 60, exit 40, inventories 20 and 20, source queue 20. Offers then stop and the sink cap is lifted. The source queue is still above 15 one step later. The network is empty before 400 s, and not before 140 s.

A closed downstream end fills both links to 30. At 100 s the upstream entry is 60, the transfer is 30, the exit is 0, and the source queue is 40. The queue is still 40 at 120 s and at 135 s. It does not clear when the exit reopens. All 100 offered vehicles eventually arrive.

A downstream link with capacity 0.5 veh/s and derived wave 2 m/s never receives more than 2.5 vehicles per step. At 100 s the upstream entry is 65, the downstream entry is 45, the exit is 40, the inventories are 20 and 5, and the source queue is 35. The source is still empty at 30 s and holds 2.5 at 35 s. Removing the offer drains all 100 vehicles.

A connector capped at 0.25 veh/s over [20, 80] s moves 15 vehicles in that window, never more than 1.25 in a step, and never more than 5 in any step. A connector held at zero over [30, 70] s moves nothing in that window, and the first step after it is at most 5. Both runs finish empty with the offered mass at the sink.

A 384 m boulevard, a 2,000 m highway (100 km/h, 6,000 veh/h, jam density 0.42 veh/m, derived wave 4.62962963 m/s), and another boulevard keep a 6-vehicle pulse until the sum of the free-flow delays. The highway is one link. Its ring has fewer than 120 entries, not one entry per 100 m. A 5,000 m highway is likewise one link, with fewer than 250 history entries, and its 4-vehicle pulse arrives intact. An exit cap of 0.25 veh/s holds inventory inside storage on every link. The source queue is still empty at 150 s, so the restriction has not jumped back across the highway. A 50 m connector between two boulevards forces the step down to at most 3.6 s and still delivers its pulse.

Two disjoint corridors, one carrying 0.123456 vehicles and one closed, do not affect each other. Ring and full histories agree, including after a multi-hour idle and a second pulse. A merge, a two-link cycle, and a connector from a link to itself are rejected.

## Conservation

At every checked step, offered vehicles equal the source queues plus the inventory on the links plus the sink completions. Internal transfers cancel. The long runs below were timed with the per-step assertions off, after an invariant probe had passed, and the final residual was still computed.

The largest final residual in the scale runs is \(1.25 \times 10^{-6}\) vehicles, on the 80,000-link two-hour run, against an offer of 8,097,300. The network gate is \(\max(10^{-7}, 10^{-10} \times \text{offered})\). No run exceeded it. No storage or budget violation was reported. The analytical fixtures recorded no guard hits.

## Comparison with the cell model

The cell comparison uses `RoadFlow.SendingReceiving` and does not change `DynamicDay`, `AggregateRun`, or `PhysicalRunInput`.

On the aligned free-flow pulse, two 50 m cells at the same triangle match the link model exactly: the exit and the end-of-step queue differ by 0. On the aligned closure, the link model holds 30 vehicles at 40 s. The cell model holds 28.75. At 70 s both have discharged all 30. The link model is the one that matches the analytical jam; the cell model is a little slow to fill and then catches up.

On the boulevard pulse, the link model has discharged all 30 vehicles at 90 s. A matched four-cell corridor, using the derived wave, has discharged 29.049. The production wave of 5 m/s gives the same 29.049, because this pulse is uncongested and the backward wave is not doing any work. Vehicle-time over 120 s is 979.44 for the link model and 979.41 for both cell diagrams. The cell model is behind by about one vehicle at 90 s and agrees closely on time spent. That is numerical diffusion in the cells, not a difference between the two diagrams.

## Larger steps

A single boulevard is offered 1 veh/s and the exit is closed, then reopened. The closure ends on a grid point of both the 5 s reference and the candidate. Cumulative exit at the end of the offer, the peak end-of-step queue, and the time until the network is empty were compared.

| Candidate step | Exit gap | Raw vehicle-time gap | Held vehicle-time gap | Queue gap | Onset / recovery | Allowed window |
|---:|---:|---:|---:|---:|---:|---:|
| 10 s | 0 | 7.84% | 0.16% | 0 | 5 s / 5 s | 15 s |
| 15 s | 0 | 15.67% | 0.33% | 0 | 10 s / 10 s | 20 s |
| 20 s | 0 | 24.19% | 1.22% | 0 | 15 s / 15 s | 25 s |
| 25 s | 0 | 19.38% | 0.35% | 0 | 20 s / 20 s | 30 s |

Exit counts, end-of-step queues, and the held vehicle-time (road time plus queue time, without counting a vehicle that enters during the step as queued for the whole step) meet the screening targets. Onset and recovery stay inside one candidate step plus one reference step. The raw vehicle-time, which follows the cell model's rule of counting the step's offer before it enters, misses the 5% target. The miss grows with the step because every admitted vehicle contributes one step of queue time. It is an accounting artifact, not a second queue. No coarser step is adopted. The experimental default remains 5 s.

## Performance

Times are the median of three runs after one warmup, except where a range is a single sample. Physics time excludes setup. The invariant probe passed before the timed runs.

| Run | Elements | Physics median | Range | History | Residual |
|---|---|---:|---:|---:|---:|
| 1 link, ring, 24 h | 1 link, 17,280 steps | 0.039 s | 0.014–0.047 | 576 B | 0 |
| 1 link, full history, 24 h | same | 0.010 s | 0.009–0.010 | 553 KB | 0 |
| 10 loaded links, ring, 24 h | 172,800 link-steps | 0.060 s | 0.059–0.063 | 5.8 KB | 0 |
| 10 loaded links, cell model | 40 cells | 0.063 s | 0.060–0.066 | — | — |
| 100 loaded links, ring, 24 h | 1,728,000 link-steps | 0.394 s | 0.387–0.478 | 58 KB | 0 |
| 100 loaded links, full history | same | 0.336 s | 0.328–0.367 | 55 MB | 0 |
| 100 loaded links, cell model | 400 cells | 0.511 s | 0.462–0.588 | — | — |
| 100 links, ring, 10 s | 864,000 link-steps | 0.197 s | 0.193–0.206 | 32 KB | 0 |
| 100 links, ring, 20 s | 432,000 link-steps | 0.093 s | 0.087–0.095 | 19 KB | \(10^{-12}\) |
| 2,000 m highway, ring, 24 h | 1 link, 89 entries | 0.010 s | 0.009–0.010 | 2.8 KB | 0 |
| 2,000 m highway, cell model | 15 cells | 0.008 s | 0.008–0.009 | — | — |
| 5,000 m highway, ring, 24 h | 1 link, 218 entries | 0.009 s | 0.009–0.010 | 7.0 KB | 0 |
| 5,000 m highway, cell model | 36 cells | 0.023 s | 0.022–0.024 | — | — |
| 1,792 links, 2 h | 2,580,480 link-steps | 0.487 s | 0.453–0.571 | 1.0 MB | \(10^{-10}\) |
| 1,792 links, cell model, 2 h | 10,321,920 cell-steps | 0.359 s | 0.310–0.388 | — | — |
| 1,792 links, 24 h | 30,965,760 link-steps | 6.522 s | 5.745–8.970 | 1.0 MB | \(10^{-9}\) |
| 1,792 links, cell model, 24 h | 123,863,040 cell-steps | 8.258 s | one sample | — | — |
| 8,000 links, 2 h | 11,520,000 link-steps | 2.847 s | 2.718–4.846 | 4.6 MB | \(10^{-8}\) |
| 8,000 links, 24 h | 138,240,000 link-steps | 37.518 s | 34.996–38.118 | 4.6 MB | \(10^{-9}\) |
| 40,000 links, 2 h | 57,600,000 link-steps | 15.538 s | 14.274–15.952 | 23 MB | \(10^{-7}\) |
| 40,000 links, 24 h | 691,200,000 link-steps | 183.479 s | 174.105–194.203 | 23 MB | \(10^{-7}\) |
| 80,000 links, 2 h | 115,200,000 link-steps | 30.304 s | one sample | 46 MB | \(10^{-6}\) |

The 1,792-link network is 112 disjoint corridors of 16 boulevard links, with no branches. One third are empty, one third carry a free-flow pulse, and one third are held by a 0.4 veh/s exit cap. The 8,000, 40,000, and 80,000 link runs use the same pattern. Working set stayed between about 70 MB and 165 MB. The timed runs did not collect generation 0 except once on the 1,792-link day. Setup is under 0.02 s. Allocations during the repeated runs are the report arrays, not per-step objects.

On a loaded 100-link day the ring model takes 0.394 s and the four-cell model takes 0.511 s, about 1.3×. At 10 links they tie. On the 1,792-link day the link model takes 6.5 s and the cell model 8.3 s, about 1.3× again. On the two-hour sample the cell model was faster (0.36 s against 0.49 s). The 2× objective is not met. The budget phase, which is the delayed history read, is about two thirds of the link-model time. A full history is slightly faster at 100 links and much larger; at 40,000 links a full day of history would be gigabytes, so the ring stays the default. A single long link does not show a stable win at 2,000 m (both finishes are about 10 ms). At 5,000 m, 36 cells take 0.023 s and the one link takes 0.009 s.

Once the network is large, the cost settles near 210–270 ns per link-step. The scalar floor for 1,792 links and a 5 s day on this machine is about 6.5 s. That is only the boundary update. It is not a city-day time and it does not include commodities.

## Production path

`RoadFlow.WaveSpeed` is still 5. `RoadFlow.RoundoffCutoff` is still \(10^{-8}\). `DynamicDay.Run`, the aggregate cell solver, the matched reference, static demand, BPR, and the run button were not modified. With the benchmarks left disabled, 280 tests passed, including the existing suite and the new link-transmission tests.

## Recommendation

The scalar model is ready to carry commodities in a later stage. The budgets and the grants are already separated, so a later solver can decide which vehicles are allowed to use a budget without changing the cumulative counts. The analytical gates, the histories, and conservation hold.

It is not a reason to retire the aggregate cell solver or to move the production button. The speed gain against an equal-step four-cell corridor is about 1.3× on the longer samples and absent on the short ones. No coarser step is adopted. Stage 7C is not started.

## Follow-up before Stage 7C

The measurements above describe the original implementation. A follow-up on 11 December 2026 fixed partial-step service caps. Each scheduled interval now contributes at most the physical capacity of the boundary, and gaps use that capacity. For connectors the lower of the two link capacities applies. Every link must have both boundaries, and only sources can receive offers.

The runner now computes interpolation weights once per link and commits both cumulative counts under one step tag. History storage fell from 32 to 24 bytes per entry. Setup timing now includes engine allocation. The fixed 5 s default and the production solver selection are unchanged. Both cell solvers now add fallback demand once per approach group without scanning other junctions for each movement.

Release reruns used the small and city corridor tests above, with one warmup and three timed samples per LTM case. Against the pre-change checkout at `7598f3b`, median physics time fell from 0.316 to 0.134 s for the loaded 100-link day, from 0.565 to 0.217 s for 1,792 links over two hours, and from 5.779 to 2.372 s for the 1,792-link day. The last case completed all 179,820 vehicles with an absolute residual below 10⁻⁹ vehicles.

The four-cell comparison took 0.340 s for the 100-link day, 0.237 s for the 1,792-link two-hour case and 5.832 s for the 1,792-link day (one timed sample for that last comparison). The day runs cleared 2× in this sample. The two-hour comparison reached only 1.09×. These are disjoint scalar corridors. Stage 7C and a multicommodity city benchmark remain open.
