# Transport and accessibility

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**What opportunities can residents reach, and at what cost?**

## Inputs

Placed blocks supply boulevard connections. Player highways are separate links with access at designated interchanges. [Highway sections, boulevard ramps and freeway turns](../../traffic/highways.md) can have different capacities in each direction. Road designs, signal timing, parking supply, travel settings, worker assignments and shopping visits determine the estimates.

## Perimeter streets

In **Map → Streets**, choose a width and click a block edge. The colored lines show the current widths. Hover to check a road. Right-click it to restore the default boulevard. Turn on the Infrastructure layer to see and edit streets.

| Street | Lanes each way | Estimated vehicles/hour each way before signals |
| --- | ---: | ---: |
| Local arterial | 1 | 1,800 |
| Boulevard (default) | 2 | 3,600 |
| Major boulevard | 3 | 5,400 |

Two adjacent blocks share one road. Each edit applies between corners or existing width changes, including any entrances and highway exits along that section. Removing the last bordering block clears the road. Widths belong to the map, so other copies of a block remain unchanged. Existing maps start with boulevards everywhere.

Width affects running capacity, estimated queue storage and through/right service at signals. Each approach retains one dedicated left-turn lane. All widths use the same boulevard speed setting. Parking and ramp capacities stay unchanged. These are game estimates. GP-151 checks the shared road, signal behavior, save and rewind.

## Decision

Build legal directed routes. The free-flow screen checks both directions before parking allocation. Estimate internal circulation, search, walking and connected overflow parking. Work and shopping have different departure curves. Price the expected use of roads and signals, then update costs within a bounded feedback loop. The selected method controls spillback and work reservations. Developing turns also check shopping road capacity. Adaptive routes protects individual links where an observed delay exceeds the entire work budget. This limits the surge when the road reopens. See [shopping feedback and recovery](../validation/shopping-feedback.md).

Expected daily work cost is outward seconds plus return seconds. A 1,800-second outward trip with a 3,600-second return is eligible. A 3,601-second return exceeds the budget. A missing measurement is distinct from an absent path.

## What to inspect

Compare accessibility before and after the intervention, both directions, affected residents, final above-budget hires, deferred demand, estimated remaining queues and unmet shopping. A highway crossing a boulevard helps only if there is a usable connection.

## Tradeoff

Statistical pricing avoids simulating each trip. Estimated pressure cannot prove an exact physical bottleneck, traffic volume or queue location. An improved route can attract enough additional demand to become congested.

## Code and evidence

[PerimeterRoad](../../../src/Model/PerimeterRoad.cs) · [HighwayPlan](../../../src/Model/HighwayPlan.cs) · [TrafficGraph](../../../src/Model/TrafficGraph.cs) · [Parking](../../../src/Model/Parking.cs) · [AccessRoutes](../../../src/Model/AccessRoutes.cs) · [SignalTiming](../../../src/Model/SignalTiming.cs) · [CongestionEstimate](../../../src/Model/CongestionEstimate.cs) · [SpillbackStudy](../../../src/Model/SpillbackStudy.cs) · [WorkAccess](../../../src/Model/WorkAccess.cs)

GP-028 checks asymmetric journeys, GP-086 overflow parking, GP-092 highways, GP-150 directional capacities and GP-079 bypass response. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
