> Historical snapshot. See the [current solver and acceptance policy](../docs/traffic/README.md).

# Traffic simulation — current state

Handoff for revising the next-step instructions. This describes the code as it is, not a proposal. The previous Stage 4 / Stage 5 specification was written without this repository. Where it disagrees with this note, this note wins.

The simulation is a static weekday assignment on the boulevards around blocks. It does not move vehicles, grow queues, or change routes when roads are crowded. Intersection dots are a signal estimate on top of that assignment.

## What the next instructions must not assume

- Time is not hourly. The clock and the stored curves have 144 steps of 10 minutes. The editable graph has 48 points of 30 minutes; the two 10-minute steps between points are interpolated.
- There is no user setting for lanes or vehicles per hour per lane. Both controls were removed. Every boulevard has the same cross-section.
- Do not add a second signal model. Do not apply a flat 45% green, and do not replace 1,800 veh/h/lane with about 810. The junction model below already splits green from the traffic on each branch.
- A trip is not one stored route. Flow is split across every equal free-flow path. One Dijkstra predecessor would disagree with the assigned-demand map.
- Block edges are about 768 m, split in half at the access point, so a typical link is about 384 m. An 800 m edge is only a valid unit-test fixture.
- Shopping already has a return schedule: `ShoppingReturnDelayHours` (default 1), wrapping midnight. Do not invent a 45-minute dwell.
- `CapacityPerHour` on a link is the through-lane discharge, 3,600 veh/h on a real boulevard. It is not the signal capacity. The dot and the road color answer different questions.
- Roads drawn inside a block template are not the boulevard network. Their `RoadVehiclesPerHourPerCell` (800) statistic must stay out of this model.

## City geometry

A cell is 3 m. A standard block is 256 cells, so 768 m. People, jobs, and shop floor area live on the placed block. The boulevard graph is built from the outer edges of those blocks (`BoulevardGraph.FromParcels`).

- Each edge is split at the midpoint, where the block connects. A full side becomes two links of about 384 m.
- Every physical segment is two directed links. `TrafficLink.Opposite` is the other direction.
- Nodes are corners and those mid-edge access points. A block centroid is not a node.
- Reaching the boulevard costs `AccessSeconds` (default 45), added outside the link. A trip that stays inside one block costs `IntrablockSeconds` (default 120) and never enters the graph.
- Search starts at the origin block's own access points, so a path cannot cross another block's interior.
- Coordinates: +X is east, +Y is south. Traffic drives on the right. A positive turn angle is a right turn.
- A node is an intersection only when it has at least three incoming boulevard links. A mid-edge access point has two neighbors and is not a signal. A bend in a single boulevard is not a signal.

Link fields that exist today: `From`, `To`, `LengthMeters`, `TimeSeconds` (length / free-flow speed), `CapacityPerHour`, `RoadId`, `Opposite`. Free-flow speed is one city-wide setting, `BoulevardSpeedKmh`, default 50.

## Demand and routes

`TrafficDemand.Compile` builds the graph and the assignment for the current city. The player presses Calculate. Moving the clock does not rebuild paths.

Inputs, all editable in the traffic panel except the cross-section:

| Input | Default |
|---|---|
| Employed residents | 50% |
| Workers who attend that day | 80% |
| Shopping visits per resident | 30% |
| Work car mode / occupancy | 80%, 1.2 |
| Shopping car mode / occupancy | 70%, 1.5 |
| Work time sensitivity `TauWorkSeconds` | 1,200 s |
| Shopping time sensitivity `TauShopSeconds` | 480 s |
| Boulevard speed | 50 km/h |
| Shopping return delay | 1 hour |

Workers and shopping visits are allocated with a gravity weight `attraction * exp(-freeFlowSeconds / tau)`. Same-block trips are kept in the block report and are not poured onto links. Workers who cannot reach a job, and shopping that cannot reach a shop, are counted as unmatched / unmet and are not assigned a path.

`PathDag` keeps every boulevard link that lies on a free-flow shortest path. At each node the flow splits in proportion to how many equal-time paths use each outgoing link. The stored result of that pour is four daily vehicle totals per directed link:

- `WorkOut` — home to work, profile `ToWork`
- `WorkBack` — work to home, profile `FromWork`
- `ShopOut` — home to shop, profile `Shopping`
- `ShopBack` — shop to home, the shopping profile shifted by the return delay

`VehiclesPerHour(step)` is `daily * (share of the day in that 10-minute step) * 6`. The `* 6` makes the figure a vehicles-per-hour rate for that 10-minute intensity. An hour whose 35% is spread evenly across its six steps shows the same veh/h rate as “35% of the day in that hour.” The same profile is applied to every link of the path at the same clock time. There is no travel-time offset along the route.

Profiles are 144 numbers totaling 100%. The graph editor exposes 48 knots. `SetKnot` rescales the other knots so the day stays 100%, then `WriteKnots` spreads each knot across its three 10-minute steps, leaning toward the next knot. Ctrl+Z and Ctrl+Shift+Z undo those drags while the traffic tab is open.

Turn volumes exist only at intersections. For each origin's pour, flow that both enters and leaves a junction is split by incoming share times outgoing share and added to `Movement.Daily` in the same four buckets. A single path becomes one turn. Merged equal-time paths are mixed, which matches the assignment. Vehicles that appear or disappear at an access point are not turns. Mid-block nodes are not given turn records.

`TrafficDemandResult` holds the graph, parcels, per-link volumes, per-junction movements, per-block reports (workplaces and shops), and the free-flow time matrices. `Path(origin, destination)` can rebuild one predecessor path for the highlight. The volumes themselves are the multi-path split, not that single path.

## Intersection signal

`IntersectionModel` is the capacity model. Constants:

- 2 through lanes per direction, saturation flow 1,800 veh/h/lane, so link `CapacityPerHour` is 3,600
- 1 dedicated left-turn lane, 1,800 veh/h while it has green
- Right turns share the through lanes and count in the through group
- U-turns use the left lane
- 4 seconds lost per phase that has demand
- Webster cycle `C = clamp((1.5 L + 5) / (1 - Y), 60, 150)` seconds

For each approach, at the selected 10-minute step:

```text
yLeft    = leftVolume / 1800
yThrough = (throughVolume + rightVolume) / 3600
```

Approaches whose headings differ by about 180° (tolerance 0.6 rad) are one axis. Each axis contributes up to two phases, and only if that movement has volume: a left phase whose critical ratio is the worse of the two opposing lefts, and a through phase whose critical ratio is the worse of the two opposing through groups. A stem with no opposite is its own axis. `Y` is the sum of those critical ratios.

- No demand: saturation 0, no cycle.
- `Y >= 1`, or lost time consumes the cycle: saturation is infinite, drawn dark red.
- Otherwise the degree of saturation is `X = Y / (1 - L/C)`.

Green for a phase is `(1 - L/C) * yPhase / Y`, shared by both approaches in the pair. The critical approach's v/c equals `X`. The quieter approach of the same phase is lower. Empty phases are omitted, so a crossing with no left turns does not pay for a left phase.

This is not a queue. An infinite `X` means the assigned rate cannot get a green long enough. Nothing spills back, and the next 10 minutes do not inherit the overflow. Routes do not change.

On the current Los Angeles save this produced 208 blocks, 1,792 directed links, and 221 junctions (193 with four legs, 28 with three). At 08:00, 110 junctions were at least half saturated and 10 had `Y >= 1`. That is a measurement of one city, not a requirement.

## What the player sees

The traffic tab shares the map header (save, city name, population, year, turn buttons). Census stays on the map tab.

- Calculate traffic runs the assignment.
- The clock is 00:00 through 23:50.
- Assigned demand colors links by veh/h. The legend thresholds are fixed (under 500, 500–1,000, above 1,000).
- Saturation colors links by `VehiclesPerHour / CapacityPerHour`. On a real boulevard that denominator is 3,600.
- Dots are drawn on every junction whenever traffic is visible, in both modes. Color is the signal `X`: green under 50%, yellow-green, orange, red, dark red above 100%. The worst dots are painted last. Radius is 4.5 screen pixels so a zoomed-out city still shows them; they overlap until the player zooms in.
- Hovering a dot lists each bound (eastbound, southbound, …) with left, through, and right vehicles per hour, the v/c of left and of through-plus-right, the cycle, the phase count, and `Y`.
- Hovering a link lists the four demand components and the through capacity. If that link is an approach, it also lists the signal ratio.

## Code map

| Piece | File |
|---|---|
| Clock, curves, 30-minute knots | `src/Model/TrafficSettings.cs` |
| Boulevard graph | `src/Model/TrafficGraph.cs` |
| Assignment, edge volumes, turn attribution | `src/Model/TrafficDemand.cs` |
| Signal | `src/Model/IntersectionModel.cs` |
| Panel, graph editor, undo | `src/App/TrafficPanel.cs` |
| Hover text | `src/App/TrafficText.cs` |
| Link colors and dots | `src/View/WorldCanvas.cs` (`DrawTraffic`) |
| Tests | `tests/TrafficDemandTests.cs`, `tests/TrafficSettingsTests.cs`, `tests/IntersectionTests.cs` |

Tests compile `src/Model` and `src/Io` only. View and panel changes are not covered by them.

## How to revise the next step

The goal of the next step is still congestion that comes from finite capacity, not a new routing model. The player must be able to keep the current assignment and the current signal dots, and choose any new view beside them.

Revise the old specification along these lines:

1. Leave Assigned demand and Saturation in place. A new estimate or a dynamic run is another mode, started by an explicit action, then scrubbed with the existing 10-minute clock. Dragging the clock must not rerun the day.
2. If a static travel-time estimate (BPR or similar) is still wanted, apply it to the existing 10-minute `VehiclesPerHour` and the existing link free-flow time. Do not divide by 3,600 again. Do not present it as the intersection saturation; the dots already are that. Classical BPR is only about 15% slower at capacity, so say “estimated” and keep it from feeding the router.
3. Do not invent signal timing. If a later physical model needs a discharge limit at the stop line, take the green fraction this intersection model already computed for that 10-minute step. Ordinary links and mid-block access points stay at the 3,600 veh/h through capacity.
4. Any dynamic model has to follow the path-DAG split, not a single route id. Junction turn totals already exist as `Movement.Daily`. Edge totals alone are not a turn matrix. Between junctions, only the edge totals are stored.
5. Keep returns as they are in the static view. If a dynamic day couples them to arrivals, release `FromWork` and the delayed shopping profile only up to the vehicles that have actually arrived. Do not add a separate dwell.
6. Build the physical model on fixtures first: one corridor, then a small crossing, then the city. The Los Angeles save is already large enough that a 5-second cell model needs a measured cost before it is wired to the button.
7. Do not simulate block interiors, agents, lane changes, parking scarcity, or congestion-aware route choice in this step.
