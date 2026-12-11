# Shared destination routing

11 December 2026. This is the work that followed the failed exact-continuation gate in `traffic commodity measurement.md`, under the revised plan `traffic_simulation_stage_6_destination_routing_revised.md`. It covers the reference freeze, the diagnosis of the old splits, and the shared shortest-path policy. The cell solver was not rewritten. Stages 6C, 6D, 6E, and 6F are not started.

## 1. Commits

Both are on `main`.

| Commit | What it contains |
|---|---|
| `0c42a8b` | The per-tour day solver that was measured, plus `RouteCommodity` as a diagnostic. The traffic button runs one cold day from midnight. |
| `6619536` | `DestinationRouting`. The day solver does not call it. |

`0c42a8b` is the reference. `6e4c9a7`, quoted in the earlier measurement note, does not contain the continuation compiler. Compare a later routing experiment with `6619536` for the policy and with `0c42a8b` for the road solver.

The cold-start button is a behaviour change inside the freeze, not a result of the new policy. `Main` calls `DynamicDay.Run` without a warm-up count, so the default of zero days is used. The status line is "Running the day from midnight. The roads start empty, and everyone starts at home." The progress clock is the simulated clock only. Headless tests that pass `warmupDays` explicitly are unchanged. A finished dynamic report is still dropped when the city stamp changes, and a curve edit still does not change that stamp.

## 2. What the old splitter actually does

`PathDag` is built from one origin. `BoulevardGraph.Route(origin, towardOrigin)` writes the free-flow time from that origin's accesses. An edge stays in the DAG when it lies within `TightSeconds` (0.0001 s) of that origin's shortest-path distances. Path totals are ordinary doubles, summed in origin order. At a node the stored split is `ways[successor] / ways[node]`.

If link times are positive and additive, and a node lies on a shortest path from an origin to a destination, every shortest suffix from that node is also a shortest path from the origin. The set of legal exits at the node does not depend on which home the car came from. Upstream path totals cancel in the ratio: a home with W ways into the node and a home with one way produce the same reduced split, as long as both include the same downstream edges.

They can still disagree as stored doubles. `W / (3W)` is not required to have the same bits as `1 / 3` once the totals differ, and past 2^53 a path total is no longer an exact integer. `RouteCommodity` interned those bits. One noisy node makes every upstream signature unique. That is enough to explain a class count close to one signature per tour per choice node, without any home having a different legal exit.

The city measurement confirmed that reading. It did not find a second cause.

## 3. The shared policy

`DestinationRouting.Compile(graph, destinations)` builds one policy per destination block. Work and shopping reuse it. A return is the policy of the home block. Purpose, leg, cohort, and origin are not part of the key.

The distance comes from the existing reverse search, `graph.Route(destination, towardOrigin: true)`. `RemainingSeconds(destination, node)` is that distance. It includes the destination's access cost and does not include the origin's access cost. The origin cost is the same for every access of one block, so it cancels when the departure is chosen.

A road edge `u → v` with time `c` is eligible when `c > 1e-9`, the remaining distance strictly decreases, and

```text
abs(D[u] - (c + D[v])) <= 0.0001 seconds
```

That is the same near-tie the old DAG uses. An edge 0.00005 s longer is kept. An edge 0.001 s longer is dropped. Both cases are tested. A zero-time road edge is skipped, so a zero-cost cycle cannot enter the policy.

An access of the destination is a sink when its remaining distance is within 0.0001 s of the connector cost. The sink can sit beside a road edge when both are equal cost. The sink id is the link value `-1`.

Suffix counts are processed from the destination outward:

```text
H(sink) = 1
H(u) = sum of H(v) over eligible exits
p(u → v) = H(v) / H(u)
```

The sum is a log-sum-exp, so a grid whose path count leaves the exact integer range still produces finite probabilities. Branches are sorted by link id. The last branch receives the residual, so the stored probabilities sum to 1. `MaxSplitError` is the largest gap of the raw exponentials before that residual. On the city it was 9.992×10⁻¹⁶.

Departure from an origin uses the accesses that minimise `D[destination, access]`, within the same 0.0001 s. Their weights are the suffix counts, and each access then applies its own exit probabilities. The first-link fractions are the road exits only. Two accesses that choose the same first link are added together.

Same-block trips are rejected here as unreachable, which matches the old rule that they never become boulevard traffic. A different block that shares the destination's access node has no road link: `DeparturePlan.ZeroRoad` is 1 and the road list is empty. Replay counts that mass as arrived, not as a link flow and not as a loss. On the loaded city this case carried zero vehicles. An origin with no finite distance returns `Unserved = 1`, and replay reports the whole injection as `Lost`.

`Replay(graph, origin, destination, mass)` pushes the departure through the policy. Every served vehicle in the tests arrives. A walk that fails the cycle guard adds the remainder to `Lost`. The city replay did not hit that guard.

The physical class this policy is meant to feed, later, is the one in the revised plan:

```text
K = (destination block, purpose, leg, committed next link or sink)
```

Nothing in the current day solver stores that class. `DynamicDay.Run` is still per-tour packets.

## 4. Small graphs

Nine tests in `DestinationRoutingTests` run in the normal suite.

| Case | Result |
|---|---|
| Equal diamond | 50/50, the injected mass arrives, every chosen edge reduces the remaining time within the tie |
| Three parallel edges against one | 75/25 |
| Two homes, one meeting node, two suffixes with counts 2 and 1 | Both old tours store 2/3 and 1/3, and the shared policy stores the same values |
| One home through the fork, one home with a shorter bypass | The bypass home leaves only on the bypass. The fork policy stays 50/50 for anyone who does enter it |
| Parallel edges, 10 s and 10.00005 s | Both kept, half each |
| Parallel edges, 10 s and 10.001 s | Only the short edge |
| 22 layers of 6 equal roads | Each first edge is 1/6. Source remaining time is 240 s, which is 23 hops of 10 s plus the 10 s connector. Injected mass arrives |
| Two blocks on one access node | Zero-road transfer, no link flow. Asking for the same block is unserved |
| Origin with no path | The injection is reported as lost |

A tenth check replays the old diamond tours, including the three-against-one diamond, and matches the shared-policy link flows to five decimal places.

## 5. The saved city

One Release run, `MEGABLOCK_BENCH=1`, test `Saved_city_policy_diagnosis`. The save is the working city loaded from `data/` through `ProjectStore.Load`: 208 blocks, 6,480 loaded tours, 218,629.5 loaded vehicles. The note is `%TEMP%\megablock-policy.txt`.

The comparison walks every outbound choice list (`TourRoute.OutAt`). It does not walk the return lists one by one. Returns are included in the mass replay: each tour is pushed to its activity and back to its home.

| | Count |
|---|---:|
| Destination policies | 208 |
| Outbound choice lists compared with the policy | 377,029 |
| Same bits | 299,258 |
| Same exits, absolute gap below 1×10⁻⁹ | 77,771 |
| Same exits, gap at least 1×10⁻⁹ | 0 |
| Different exits | 0 |
| Pairs of old tours at the same node and destination | 366,903 |
| Those pairs, same bits | 303,984 |
| Those pairs, last-bit noise only | 62,919 |
| Those pairs, a real shift or a different exit | 0 |

The largest absolute gap in either comparison was 6.661×10⁻¹⁶.

| Mass check | Value |
|---|---:|
| Loaded vehicle mass | 218,629.5 |
| Arrived, outbound plus return | 437,259.0 |
| Zero-road mass | 0 |
| Lost mass | 0 |
| Tours whose service changed | 0 |
| Sum of absolute work-link differences | 0.0 |
| Sum of old work-link flows | 2,206,254.9 |
| Relative work-link gap | 0.0000 |

The link-flow total is larger than the vehicle mass because a vehicle is counted on every link of its path. Shop-link volumes were not compared. The work comparison is the outbound work bucket only.

| Time | Seconds |
|---|---:|
| Old route compile | 3.19 |
| Shared policy compile | 0.39 |
| Split error before the residual | 9.992×10⁻¹⁶ |

## 6. What this allows, and what it does not

The old and new static routes are the same assignment on this save, down to the last bit of noise. A shared policy does not, on this city, move flow onto a different boulevard. The authorised modelling change is real in the type: a later origin that developed a different shortest-path DAG would follow the destination policy instead. No such origin showed up in the 377,029 lists.

The 1.8× exact-class result is explained. About one choice in five is a different double for the same ratio, and the signature chains that difference to the source. Merging on the destination and the committed next link is the grouping the measurement already counted at about 17× on the 05:10 bin (80,448 keys against 1,393,556 packets). That count was taken on the old solver. Because the exits match, it is the right offline estimate for this policy. It is not a measurement of a new cell solver, and it is not a speedup.

`DestinationRouting` is not used by `DynamicDay`, by the assigned-demand map, by `Movement.Daily`, or by the route highlight. The map the player sees is still the origin-based pour. Signals still read that pour. Building the policy and then showing the old assignment as if it were the new one would be a false label. They happen to agree on this save. A later city might not.

## 7. Left for the aggregate solver

The revised plan's next stage is a second physical solver beside `DynamicDay.Run`. It has to store amounts by destination, purpose, leg, and committed next link, keep the current cell equations and signal budgets, and measure its own live records on the continuous 00:00–05:20 prefix. The target in the plan is at least 10× fewer road records than the old packet counts, together with a measured wall-time cut. The 80,448 figure does not clear that gate by itself.

Also still open, and not part of this routing change:

- Statistical attribution of arrivals back to homes, and the blocked-origin error that comes with it.
- A per-tour adapter that uses the new policy only so the physical merge can be checked apart from the route change. On this save that adapter should match the reference, because the routes match.
- Rebuilding `Movement.Daily` from the policy splits, and pointing the signal dots at that demand, once the policy is the assignment the player sees.
- The stamp still ignores the 144 curve samples. A knot edit does not drop a finished day.
- A sink commitment is still charged to the through green. Cells and access queues are still not drawn. Reported speed can still exceed free-flow.
- The full Los Angeles day was not run.

## 8. Files

| File | Role |
|---|---|
| `src/Model/DestinationRouting.cs` | Policy compile, departure, replay |
| `tests/DestinationRoutingTests.cs` | The nine fixtures and the gated city diagnosis |
| `src/Model/DynamicDay.cs` | Unchanged reference solver. Optional packet observer stays null in the game |
| `src/Model/RouteCommodity.cs` | Exact-bit diagnostic from the failed gate. Not used by the policy |
| `src/App/Main.cs` | Cold day from midnight |
| `src/App/TrafficPanel.cs` | Progress clock without a warm-up caption |

The game project rebuilt with no warnings after `6619536`. The off-screen capture still opens the block editor. Reload Godot to run the cold-day button.
