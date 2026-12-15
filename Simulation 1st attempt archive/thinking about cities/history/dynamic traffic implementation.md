# Dynamic boulevard traffic — what is implemented

December 2026. This describes the code that is in the repository after stages 4 and 5 of the revised plan. It is an account of the implementation, including shortcuts and things that were measured rather than finished. The earlier note `traffic simulation state.md` still describes the static assignment this work sits on. That assignment was not replaced.

The player keeps **Assigned demand** and **Saturation**. Estimate and the dynamic maps are extra modes. Nothing here writes a dynamic report into `city.json`.

## 1. What the player can do

On the Traffic simulation tab, after **Calculate traffic**:

| Control | What it shows |
|---|---|
| Assigned demand | Existing static vehicles per hour. Unchanged. |
| Saturation | Demand divided by through capacity, normally 3,600 veh/h. Unchanged. |
| Estimate | Bureau of Public Roads speed for the selected 10 minutes. Computed from the assignment already on screen. No second path search. |
| Run dynamic day | One warm-up weekday, then the next 24 hours, on the main thread. |
| Dynamic flow | Vehicles that left each directed link during that 10 minutes, times 6, in veh/h. |
| Dynamic speed | Distance traveled on the link divided by time spent there, compared with free-flow speed. |
| Occupancy | Share of the link's two-lane storage in use over the 10 minutes. |

The clock still has 144 steps of 10 minutes. Moving it does not rebuild paths and does not rerun the day. Intersection dots are drawn in every mode from the static signal saturation, including infinite saturation. Their radius is still 4.5 screen pixels.

Hover on a road still starts with the assigned demand, the four buckets, and through capacity. Estimate mode adds estimated travel time, extra delay, and the fraction of free-flow speed. A dynamic mode adds discharge, speed, and occupancy, or a line asking for a run if there is no finished day. Junction hover is labeled assigned signal saturation.

**Calculate traffic** drops any finished day and builds a new assignment. The stamp is the existing `TrafficStamp`: placement geometry, template revision and capacities, and the scalar traffic settings. `DemandOf` does not hash the 144 curve samples. Refresh drops the dynamic report when that stamp no longer matches. A change to employment, speed, delay, and the other scalars does that. Dragging a departure knot does not. The assigned colors update immediately, because they read the live curve, and the old dynamic day stays on the map until the player calculates again or runs the day again. That is a real gap.

## 2. Files

| File | Role |
|---|---|
| `src/Model/VolumeDelay.cs` | BPR function and the `TrafficOverlay` enum. |
| `src/Model/RoadFlow.cs` | Cell geometry, sending/receiving, and a headless single-corridor runner used by tests. |
| `src/Model/IntersectionModel.cs` | Existing static `Evaluate`. New `PhysicalService` for finite green. |
| `src/Model/TrafficDemand.cs` | Existing pour unchanged. New `CompileRoutes`. |
| `src/Model/DynamicDay.cs` | Route types, the weekday simulator, and `DynamicReport`. |
| `src/App/TrafficPanel.cs` | Six modes and **Run dynamic day**. |
| `src/App/TrafficText.cs` | Hover text. |
| `src/App/Main.cs` | Calculate, run, and stamp refresh. The run uses `warmupDays: 1`. |
| `src/View/WorldCanvas.cs` | Link colors. Dots still call `IntersectionModel.Evaluate`. |
| `tests/VolumeDelayTests.cs`, `RoadFlowTests.cs`, `DynamicDayTests.cs` | New tests. Existing traffic and intersection tests still pass. |

`RoadFlow.RunCorridor` is not what the city button calls. The city calls `DynamicDay.Run`. The corridor runner is the stage 5A fixture: one line of cells, one source queue, an optional cap on the last cell.

## 3. Stage 4 — estimated speed

`VolumeDelay.Estimate` is a pure function.

```text
X = q / CapacityPerHour
T = TimeSeconds * (1 + 0.15 * X^4)
relative speed = TimeSeconds / T
```

`q` is the existing `EdgeVolume.VehiclesPerHour(step)`, already in veh/h. Capacity is the link's own `CapacityPerHour` (3,600 on boulevard links from parcels). The ratio is not capped. Closed capacity (`<= 0`) returns `Available = false`. A non-positive length or free-flow time returns the default struct, which is also unavailable. The function does not write `TimeSeconds`, the path DAG, gravity, or the signal.

Colors, only for this mode: green at or above 85% of free-flow, yellow from 65%, orange from 40%, red below that, gray when unavailable. The map width still follows the assigned demand, so a congested-but-busy road stays thick.

Checked against the 384 m, 50 km/h fixture (`T0 = 27.648 s`): q of 0, 1,800, 3,600, 5,400, and 7,200 veh/h gives 27.648, 27.9072, 31.7952, 48.6432, and 94.0032 seconds. A 5% bin of 600 daily vehicles displays as 180 veh/h because `VehiclesPerHour = departures in the bin × 6`.

## 4. Cells

Each directed link with length above 1 m and a positive free-flow speed is split into `max(1, ceil(length / 100))` equal cells. A 384 m link is four 96 m cells. Cells never cross a graph node. A link of 1 m or less, or with zero free-flow time, contributes no cells.

Per cell, two through lanes:

```text
jam density = 2 * 0.14 veh/m
storage = length * jam density
triangular capacity = v * 5 * jam / (v + 5)     veh/s
cell capacity = min(running veh/s, triangular)
```

Running veh/s is `CapacityPerHour / 3600`. At 50 km/h and 96 m, triangular capacity is about 1.03 veh/s, so the cell is capped at 1 veh/s (3,600 veh/h). Storage of a 96 m cell is 26.88 vehicles. The left-turn lane is not extra storage. It exists only as a stop-line budget.

The time step is chosen once for the whole network:

```text
dtSafe = min over cells of length / max(free speed, wave)
steps per 10 minutes = ceil(600 / min(5 s, dtSafe))
dt = 600 / steps
```

At the default boulevard this is 5 seconds, 120 steps per bin, 17,280 steps per cold day. A shorter or faster link shrinks `dt` for every link. There is no safety factor below the CFL limit, so a cell can advance by one full cell length in one step when `dt` equals `length / v`.

Sending and receiving use the stock at the start of the step:

```text
S = max(0, min(N, v * k * dt, C * dt))
R = max(0, min(Nmax - N, w * (kJam - k) * dt, C * dt))
```

All transfers are computed, then stocks are updated together. A vehicle cannot cross two cells in one step. The corridor tests check an empty road, conservation of a 10-vehicle pulse, a full receiver (`R = 0` at jam density), a short cell forcing `dt < 5`, and this bottleneck: a steady 1,200 veh/h into an exit held at 600 veh/h for 600 seconds discharges 100 vehicles and the inventory rises by 100, then the queue drains after demand stops and the cap is lifted.

## 5. Routes the day actually drives

`CompileRoutes` runs after the static assignment. It does not change workers, shops, `EdgeVolume`, or `Movement.Daily`.

For each home block it builds the same outbound and return `PathDag` the static pour uses (every equal-time shortest path, weighted by path count). For each workplace and each shop in another block it pours that one destination with the same deposit-and-push as `Pour`, then records:

- daily vehicles, using the existing conversion (work uses attendance; shopping uses 100% of the visits, then car share and occupancy);
- the first links that leave the origin accesses, as fractions of the flow generated there;
- the same kind of split for the return, leaving the activity accesses;
- at every node that this tour enters, the fraction of arriving flow that takes each outgoing link, plus a sink fraction when flow disappears there.

Generation at an access is `outgoing - incoming` for that tour's flow. A second access that the path merely passes through does not become another departure.

Same-block trips are skipped and are not counted as unserviceable. A trip with no legal departure or no legal return is added to `RoutePlan.Unserviceable` and is not loaded onto the roads. The static unmatched-worker and unmet-shopping figures are left as they were.

The split is fixed for the whole day. A queue on one access or one branch is not moved to another. When flow enters a link, it is split immediately into the movements chosen at that link's downstream node, and that choice stays attached while the flow walks the cells of the link. It is split again only when it enters the next link.

Link totals from these per-destination pours match the four static buckets on the fixtures that were tested (a corridor, an even diamond, and a 3-to-1 diamond). That is expected when the pour is linear. `Movement.Daily` is not linear: it mixes every destination at a junction and then splits by the product of incoming and outgoing shares. A tour-faithful dynamic model will not reproduce those mixed turn totals when two destinations leave a junction by different branches. The static turn report was not changed to match the tours. There is no test that prints the size of that gap on a multi-destination fork.

## 6. The weekday

`DynamicDay.Run(demand, settings, warmupDays)` compiles routes, builds cells, builds 144 green plans, then integrates `(warmupDays + 1) * 144` bins. The button passes `warmupDays: 1`. Tests that check a single cold day pass 0. Stocks are not cleared at midnight. The report arrays cover only the last 144 bins. Totals such as scheduled vehicles and home arrivals cover the whole run, warm-up included.

Each integration step, in order:

1. Add this step's outbound departures to the access queues. A tour with daily volume `V` and profile fraction `f` in the clock bin adds `V * f * dt / 600`, split by the compiled departure links. The cohort label is the absolute bin, not the clock bin modulo 144.
2. Add return credits, then release parked vehicles that are already there. New arrivals during this step cannot leave until the next step.
3. Measure pre-step road stock for the speed denominator, if this bin is in the recorded day.
4. Compute `S` and `R`.
5. Move flow between consecutive cells of the same link by `min(S, R of the next cell)`, each packet in proportion to its share of the cell. The committed next link stays the same.
6. At the last cell of a link, and from every access queue, collect requests. Scale them by signal budget, then by the receiving cell. Apply them together.
7. Whatever was not moved stays where it was, with the same commitment.

### 6.1 Packets

A packet is `(tour, leg, next link or sink, cohort, amount)`. Leg 0 is outbound. Leg 1 is the return. Amounts are fractional vehicles. Identical packets in the same cell or the same queue are merged. Amounts at or below `1e-15` are removed and added to `Roundoff`, which is included in the conservation total so the books still close. There is no per-vehicle object.

### 6.2 Returns

Work credit in a step is `V * FromWork fraction * dt / 600`, stored against the absolute day (`bin / 144`). It can be paid by parked outbound vehicles whose departure cohort falls on that same day, oldest cohort first. The released vehicles are one return queue entry stamped with the current bin, not with each parked cohort. Completion does not read that stamp. A late arrival on a later day can still pay an earlier day's credit, because release looks at every unpaid day, not only the current one.

Shopping credit uses the existing `ShoppingReturnFraction` (the shopping curve shifted by `ShoppingReturnDelayHours`, wrapping midnight). The request at absolute bin `b` belongs to departure bin `b - delay`. If that bin is before the start of the run, the request is `PriorDayRequests` and is not taken from any parked stock. Otherwise it can be paid only by the parked cohort of that exact departure bin. There is no extra dwell after arrival. `ShoppingReturnDelayHours` is only the shift of the desired return curve.

Conservation the tests assert:

```text
scheduled outbound
  = source queues + road stock + parked + completed home arrivals + roundoff

return requests
  = return released to queues + return credit still unpaid + prior-day requests
```

A return credit is not a vehicle. Home arrivals are vehicles. Activity arrivals are counted separately and are not in the vehicle balance, because those vehicles are then parked, queued, on the way home, or already home.

### 6.3 Signals

Before the loop, every junction and every clock bin is given green by `IntersectionModel.PhysicalService`, using `Movement.Daily.VehiclesPerHour` for that bin. Static `Evaluate` is not modified: if the critical sum `Y >= 1`, the dot's saturation stays infinite and the cycle shown there is still the diagnostic cycle.

`PhysicalService` uses the same opposing-axis pairs, the same left-versus-through groups, and the same lost time of 4 seconds per used phase. Differences from `Evaluate`:

- If `Y >= 1` and lost time is under 150 seconds, the cycle is 150 seconds and the remaining green is `1 - L/150`, shared by the critical ratios. The example in the plan holds: ratios 0.8 and 0.4 give greens about 0.631 and 0.316, and through budgets of about 2,272 and 1,136 veh/h. The test checks that.
- If there is no assigned demand, available green is 0. A later queue is handled by the fallback below, not by a standing green.
- If lost time is at least 150 seconds, the run fails before it starts. Four approaches cannot produce that many phases.
- If `Y < 1` but Webster's cycle is eaten by lost time, it retries 150 seconds and fails the run only if that still leaves no green.

Stop-line budgets, applied only to the last cell of an approach, and only when the node is a junction (three or more incoming boulevard links):

```text
left and U-turn budget = 0.5 * gLeft * dt          vehicles per step
through and right budget = 1.0 * gThrough * dt
```

Opposing approaches each get the phase's full green. A request larger than the budget is scaled down in proportion, after the cell's own sending limit has already been applied:

```text
request = S * (packet / cell stock)
```

Source queues are not charged a signal. They only compete for the receiving capacity of the first cell. Sinks have unlimited receiving. They are still limited by the sending cell and, at a junction, by a signal group. A sink commitment is charged to the through group. A bend or a mid-block access is not a junction, so it has no signal budget.

If a last-cell request belongs to a group whose scheduled green is about 0, that junction is recomputed for this step only. The assigned rates stay, and the first movement of each missing group is given an extra rate of `(requested vehicles this step) / dt * 3600`. That is the same allocator, not a 45% green. The extra demand is not written back onto `Movement.Daily`. The report counts how many steps did this (`FallbackSteps`). A phase that exists but is very small is left small.

Receivers are scaled after signals. Every request into one cell, from roads and from queues together, is multiplied by `min(1, R / sum)`. Two requests of 3 into a receiver of 4 become 2 and 2. That scaler is `DynamicDay.ScaleShares`. The simulator uses the same arithmetic on a reused buffer.

### 6.4 What is recorded

For each directed link and each of the 144 recorded bins:

| Field | Meaning |
|---|---|
| Discharge | Vehicles that left the link. The map shows this times 6, in veh/h. |
| Admitted | Vehicles that entered the link. Not drawn. |
| Vehicle-metres | Sum of cell length times outflow. |
| Vehicle-seconds | Sum of pre-step stock times `dt`. |
| End stock | Stock on the link at the last step of the bin. |

Speed is vehicle-metres / vehicle-seconds. If vehicle-seconds are about 0, the speed is NaN and the road is gray ("no traffic"), not red and not free-flow green. The speed is not clamped to free-flow. Occupancy is vehicle-seconds / (600 × link storage). End occupancy is end stock / storage. The map uses the mean occupancy, not the end value, and not a per-cell picture. Dynamic flow reuses the demand colors. Occupancy reuses the saturation colors. Speed uses the 85 / 65 / 40 bands.

Also on the report: scheduled vehicles, home arrivals by bin, activity arrivals, final road stock, queues, parked stock, prior-day requests, return credits, roundoff, queue-vehicle-seconds for the recorded day, cell count, `dt`, fallback steps, elapsed seconds, and whether a warm-up was used. The status line shows elapsed time, cell count, step, and warm-up days. It does not list queues, parking, or prior-day demand, though those fields exist.

## 7. Tests that passed

Model tests, in addition to the existing traffic, settings, and intersection suites:

- BPR table, monotonic times, closed capacity, and the 180 veh/h display.
- Four cells on 384 m, the sending/receiving fixture (`S = 2`, `R = 2.5`, storage 15), empty corridor, conserved pulse, bottleneck of 100 vehicles, jam not above storage, shorter `dt` on a 20 m cell at 30 m/s.
- Link-flow parity and diamond splits of 50/50 and 75/25.
- Static saturation stays infinite while physical greens match the 0.8 / 0.4 example. An opposing approach gets the same green as it would alone.
- 100 uncongested round trips finish at home. An early `FromWork` credit does not send anyone home before they have arrived.
- Shopping with a one-hour shift returns in the later bin. A zero-hour shift returns in the departure bin, without an added dwell. A 23:30 departure with a one-hour shift does not go home on a cold day; the return request is prior-day demand and the vehicles stay parked. With one warm-up day, that cohort goes home around 00:30 on the recorded day, and the new day's departures are parked at the end.
- A diamond branch with capacity 0 keeps about half the vehicles in its queue. The open branch discharges about half. They are not reassigned.
- A crossing loaded above what one bin can discharge still discharges in the next bin, when the assigned demand is zero, via the fallback.
- A block with no road, and two blocks with no link between them, schedule no boulevard vehicles.
- Two runs of the same snapshot match. A city with no people stays empty.
- Signal and receiver budgets: through green 0.40 and `dt` 5 s allow 2 vehicles per step; left green 0.20 allows 0.5.

A separate cold run of a 5×5 city, not kept in the suite because of its runtime: 25 blocks of 256 cells, 240 directed links, 960 cells, `dt` 5 s, 1,666 scheduled vehicles, scheduled and active counts matched, 83 seconds after the buffer reuse (128 seconds before it). Los Angeles was not run. It has on the order of 1,800 directed links and many more origin-destination pairs, so the button there will occupy the game for much longer than a minute. The run is synchronous. There is no progress bar and no cancel.

## 8. Deliberate limits

These were left out on purpose, matching the plan's boundary:

- No rerouting when a road is slow or blocked.
- BPR times are not given to the path search, the day, or the signal.
- No second signal model and no flat 45% green.
- No block interiors, agents, lane changes, parking search, freight, or a new demand model.
- No persistence of the dynamic report.
- The left-turn lane does not add storage. A full approach cannot send more than its two-lane `S` even if the left and through budgets would allow more.
- Movement groups in one cell are not FIFO. One movement can leave while another waits, as long as each stays inside `S`, the group budget, and the receiver.

## 9. Gaps worth a review

1. **Curve edits and the dynamic stamp.** Changing a departure knot updates the assigned map immediately but does not change `TrafficStamp`, so a finished dynamic day can remain on screen against a new profile until the player calculates or runs again.
2. **Turn parity.** Link buckets were checked. The gap between destination-faithful turns and `Movement.Daily` on a multi-destination fork was not measured.
3. **Work return cohort.** Released work trips are stamped with the bin of the release, not the departure cohort. Shopping keeps the departure bin. Home completion does not use the stamp. A future per-cohort travel time would be wrong for work.
4. **Sinks at a signal** spend through-group green. An arrival that is not a through or right turn still uses that budget.
5. **Fallback demand** is added to the first movement of the missing group, as a rate equal to this step's request. It is not a queue discharge over the whole bin, and it is recomputed every step while the phase is missing.
6. **No cell drawing.** Spillback is in the cell stocks, but the map colors the whole link by mean occupancy or by discharge. A queue against one stop line can be hidden by free cells farther back.
7. **No access-queue mark.** Queues outside the road are in the report and in the conservation total. They are not drawn.
8. **Degenerate links.** Flow that would enter a link with no cells is dropped into `Roundoff`. Boulevard links from parcels are hundreds of metres, so the fixtures do not hit this.
9. **Green when nothing is scheduled** is zero, by `PhysicalService`, until a queue triggers fallback. An empty junction does not cycle a minimum green.
10. **Runtime.** The inner step still walks every tour and every cell. Empty cells are cheap. A loaded city is not. The 5×5 measurement is the only network-scale timing. No Los Angeles figure exists.
11. **Speed proxy** can come out above free-flow because it is boundary flow times length, not a trajectory. It is shown anyway.
12. **Warm-up** is exactly one day when the button is used. The report does not claim the day has become periodic. Carryover is whatever is still queued, parked, or on the road.

## 10. Invariants the next change should keep

- Do not write BPR times into `TrafficLink.TimeSeconds` or into routing.
- Do not change `Evaluate`'s infinite saturation when `Y >= 1`.
- Do not re-split a blocked packet onto another branch.
- Do not treat a return credit as a vehicle, and do not manufacture prior-day vehicles on a cold start.
- Do not enlarge `dt` past the CFL limit to make Los Angeles faster.
- Keep the assigned-demand and saturation maps, and keep the dots on static signal saturation.
