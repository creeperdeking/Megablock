# Dynamic day — commodity measurement

December 2026. The exact-continuation gate below failed, and the revised destination-routing plan was measured after it. Read the update before the original measurement.

## Update — shared destination policy (6B.2 and 6B.3)

Reference freeze is commit `0c42a8b`. The shared policy is commit `6619536`, described in `traffic destination routing.md`. It is not wired into the day solver. Stages 6C–6F are not started.

The old origin-based split and the new shared policy are the same route on this save. Across 377,029 outbound choice lists on the loaded city (6,480 tours, 208 destination policies):

| Comparison | Same bits | Last-bit noise only | Probability shift ≥ 1e-9 | Different exits |
|---|---:|---:|---:|---:|
| Old tour vs shared policy | 299,258 | 77,771 | 0 | 0 |
| Two old tours, same node and destination | 303,984 | 62,919 | 0 | 0 |

The largest absolute probability gap was 6.7×10⁻¹⁶. Replaying every loaded tour on the shared policy delivered the injected mass on both legs (437,259 arrived, which is twice the 218,629.5 loaded vehicles), with no zero-road transfers and no lost mass. Work-link volumes matched the old `WorkOut` assignment. Policy compile took 0.39 s after a 3.19 s route compile. The tie window is 0.0001 s, the same window as the existing path DAG. Suffix counts use log-sum-exp. A 22-layer grid of 6 equal roads stays uniform past the point where raw path counts leave the exact integer range.

So the 1.8× result was not a different legal route. About one choice in five differs in the last bits of an otherwise identical ratio, because each origin stores `ways[child] / ways[node]` and those path totals differ. The exact-bit signature treats that as a different child, and every node upstream of it becomes a different class. No sampled node had a different set of exits, so a boulevard node is a sufficient routing state on this save. A turn that depended on the incoming approach was not found.

The live record count for the shared policy was not re-measured. The earlier (cell, destination, purpose, leg, next link) figure of about 80,000 on the 05:10 bin remains the best offline estimate, and it was counted on the old solver. The new cell solver has to measure its own records.

The original measurement follows.

The decision is to stop. On the saved city, an exact remaining-split class shrinks the live road records by about 1.8×. The provisional gate was 5×, with 10× preferred. A destination-only key would be about 23×, and that key mixes homes whose downstream forks differ. That mix is the one this stage was written to refuse.

## 1. What was built

`DynamicDay.Run` is still the production solver and the reference. There is no second solver and no `ReferenceDynamicDay` type. The button calls it as one cold day from midnight. The run stays on a worker thread. The progress bar is the fraction of completed 5-second steps. Scrubbing the clock does not rerun the day.

`RouteCommodity.Compile(graph, plan)` interns continuation signatures from the existing per-tour choice lists. It does not change `CompileRoutes`, `PathDag`, gravity, signals, or link flows.

A continuation is a node signature:

- salt `-1` when the tour's choice graph is acyclic, otherwise the tour index
- the terminal leaf for that destination, purpose, and leg
- branches sorted by link, then child signature, then the exact `double` bits of the probability

Equal signatures intern to one id by a full array compare. A probability tolerance is not used. The terminal leaf is shared by every tour with the same destination, purpose, and leg. A node with no choices, and a sink branch, both point at that leaf.

Choices are node-based. `Place` reads the split at `link.To`, so every approach of one tour uses the same probabilities at that node. The signature is built from those node lists, downstream first. A self-loop or a leftover cycle marks the whole tour cyclic, salts every one of its signatures with the tour index, and still assigns the leftover nodes. This city had zero cyclic tours.

The physical class is the committed stock, not the uncommitted fork:

```text
K = (link the packet is on, next link or sink, child continuation)
```

Once two tours are committed to the same next link, their unchosen sibling branches do not keep them apart. A different remaining split at the far node does. The unit test checks both sides of that rule: two 50/50 tours share the class on the approach, a 50/50 tour and a 75/25 tour do not share that approach class, and both share the class on the north link after the fork. A different activity block does not share the approach class.

`ClassOf` is what the benchmark counts. `Replay` walks the interned probabilities. `ReplayChoices` walks the tour's own lists. On the diamond, the skewed three-edge fork, and a zero-capacity branch, those two walks match per link. Departure fractions and each node split sum to one. Pushing the compiled classes through to the four static link buckets was not done. `Movement.Daily` was not compared, and it is still the mixed-stream turn record.

## 2. The measurement

One Release run, no debugger, no rendering, `MEGABLOCK_BENCH=1`, test `Saved_city_commodity_prefix`. The save is the working city loaded from `data/` with `ProjectStore.Load`: 208 blocks, 1,792 directed links, 7,168 cells, 6,480 loaded tours. Unserviceable demand is 5,892.8 daily vehicles of mass, added when a tour has an empty departure list or an empty return list. It is not a count of tours. Same-block trips are skipped before that counter.

`git rev-parse --short HEAD` printed `6e4c9a7`. That commit does not contain this compiler. `RouteCommodity.cs` and `RouteCommodityTests.cs` are untracked, and `DynamicDay.cs` and `DynamicDayTests.cs` are modified. Compare against this working tree, not against that hash.

The run is a cold start from midnight through the end of bin 31 (05:20). Bins 30 and 31 are the first two default work bins, each about 2% of work departures. They are the same continuous morning, not a cold 07:00. The observer runs only at the end of a bin, and only road packets with positive mass are counted. Queue packets are ignored. Each bin has its own sets.

| | Bin 30, 05:00–05:10 | Bin 31, 05:10–05:20 |
|---|---:|---:|
| Road packets | 1,370,354 | 1,393,556 |
| Occupied cells | 6,080 | 6,080 |
| Distinct (cell, destination) | 58,480 (23.4×) | 58,480 (23.8×) |
| Distinct (cell, destination, purpose, leg, next link) | 80,448 (17.0×) | 80,448 (17.3×) |
| Distinct (cell, exact class K) | 781,355 (1.75×) | 782,420 (1.78×) |
| Distinct (cell, K, cohort) | 781,355 (1.75×) | 782,420 (1.78×) |
| Packets per cell, median / 95th / max | 171 / 632 / 860 | 175 / 645 / 860 |

The compiler reported 416,842 continuations, 685,203 classes, and at most 1,802 classes on one link. The split error was 4.4×10⁻¹⁶. Route compilation in this process took 2.72 s and the class compilation 4.06 s. A previous Release probe compiled routes in 1.09 s; treat 2.72 s as this process, not as a regression to re-measure.

The solver's own trace, written before the counting sets of that bin, gives bin 30 at 28.10 s, with the night bins at 0.09 s and the roads empty until then. The trace's bin 31 stamp is 92.29 s cumulative. That interval includes the bin 30 hash sets, so it is not a solver time for bin 31. The whole `Run` returned in 93.18 s, counting included. The earlier debug prefix, without this observer, was 36 s then 54 s for the same two bins. Do not quote 93 s as the road update.

Cohorts add no keys on this prefix. Work outbound uses the absolute day, and shopping has barely started. A later bin could split shopping by departure bin. That was not measured.

## 3. Why 1.8× is the real number

The unit tests show that identical signatures do intern, including the committed suffix after a fork. The city does not contain those duplicates in the cells that are full.

416,842 continuations is about 32 signatures per tour-leg (6,480 tours, two legs). That is one signature per choice node of each tour. Two homes aimed at the same workplace keep their own equal-time path counts, so a fork that is 1/2 for one origin and 3/4 for another produces a different child id. Every node upstream of that fork then differs too. The live stock is still on those approaches: a busy cell holds on the order of 200 packets, about 10 destinations, and about 130 exact classes. The gap between 58,480 destination keys and 781,355 class keys is those suffixes.

A class that kept only the destination, or only the destination and the next link, would clear the 5× bar on this prefix. It would also put the 50/50 tour and the 75/25 tour in one stock on the approach, which sends the wrong share down each exit. The plan's own example forbids that merge. No probability tolerance was added to force it.

The projected Stage 6D ledger, `(link, K, tour, accounting key)`, was not counted. With this class key it would be at least as large as today's packet list, because the class does not collapse tours.

## 4. What the next plan has to decide

The reference day solver remains the button. These facts are the ones a revised instruction should take as given.

- Exact remaining-split classes do not pay for a new cell state on this save. Starting 6C on that representation repeats this measurement.
- A coarser physical stock is an approximation with a named rule: destination only, destination plus committed next link, or a stated probability tolerance. Each of those changes who can share a stop-line queue. The return ledger then attributes a mixture, not one route.
- A shared continuation tree, one DAG per destination instead of per origin, would make the exact key merge. It also changes `PathDag`. That is a routing change, and Stage 6 left routing fixed.
- The 5×5 cold day is still 48 s in Debug and 19.2 s in Release after the earlier schedule and cohort work. Those numbers are in `traffic performance.md`. They are not a city-day time.
- `traffic performance.md` says the day runs on the main thread. That sentence is stale. The day runs on a worker thread, and the bar tracks completed steps.
- Static assigned demand, road saturation, the BPR estimate, and the three dynamic map modes stay. BPR is not an input to routing or to the cell model. Junction dots are still the static signal ratio, and an infeasible cycle is still drawn as infinite.
- `Movement.Daily` is still the product of mixed incoming and outgoing shares. Dynamic routing is still the destination-faithful split. A multi-destination fork will keep disagreeing. Leave that disagreement out of a performance patch.
- Known gaps that this measurement did not touch: a departure-curve edit does not drop a finished dynamic day, because the stamp hashes geometry and scalar settings and not the 144 curve samples; a sink commitment is charged to the through green; cells and access queues are not drawn; reported speed can exceed free-flow; the warm-up is one day, not a checked periodic state.

A full reference day of this city was not run. The morning prefix is the evidence. Do not extrapolate a full-day time from it.

## 5. Tests and files

`RouteCommodityTests` (3) and the ordinary `DynamicDayTests` (9) passed together. The long benchmarks, including this prefix, return immediately unless `MEGABLOCK_BENCH` is `1`. The game project rebuilt with no warnings. The off-screen capture still opens the block editor.

| File | Role |
|---|---|
| `src/Model/RouteCommodity.cs` | Continuation interning, committed class ids, replay |
| `src/Model/DynamicDay.cs` | Optional bin-end packet observer. Null in the game. Physics unchanged when it is null |
| `tests/RouteCommodityTests.cs` | Shared split, different fork, different activity, diamond replay, sums to one |
| `tests/DynamicDayTests.cs` | `Saved_city_commodity_prefix`, gated by `MEGABLOCK_BENCH` |

The prefix writes one line to `%TEMP%\megablock-commodity.txt`. With the bench variable set, the solver also appends to `%TEMP%\megablock-day-trace.txt`. That trace file is append-only and still contains earlier runs.
