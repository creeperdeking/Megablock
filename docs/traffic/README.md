# Traffic simulation

Use [the repository policy](../../AGENTS.md), the [scenario registry](validation/scenarios.json) and [validation instructions](validation/README.md) for traffic changes. The [migration report](ltm10-migration.md) supersedes the historical engine decision. Stage 6D is next.

## What runs

Static demand, saturation and estimated speed use the four assigned buckets. Calculate freezes the assignment for the current city. The separate LTM outbound preview starts at midnight with empty links and no parked vehicles. The 144 ten-minute samples omit return trips.

`TrafficSimulation.Run` compiles the destination DAG, movements, source queues, outbound profiles and static signal plans once. The worker uses a snapshot of the profiles. `TimeGrid` picks the largest bin-aligned step at or below ten seconds and every positive-capacity forward and backward delay. Check `TrafficReport.StepSeconds` and `LimitingLink`. Explicit closures have no receiving capacity.

The physical model pools storage across all labels on a link. Pending entries mature at the forward delay. Eligible labels mix in proportion to stock. The allocator applies approach budgets, movement caps and shared receiving supply once before simultaneous commit. Lost service is never reassigned within a step. Backward propagation delays the reuse of space. No road slot includes home identity.

Optional `BoundaryEvent` callbacks run synchronously after commit in deterministic order. EndSeconds is the right endpoint of the physical interval, Vehicles is fractional mass. Admission identifies the first road, Arrival the last, and DirectArrival uses access −1 and no road grant. Destination, purpose (0 work, 1 shopping) and leg (0 outbound, 1 return in fixtures) identify the ledger. An observer must never mutate physical inputs. Denied offers and internal transfers emit no journey events.

Use discharge per hour and mean storage occupancy for the dynamic overlays. Clock scrubbing only reads completed arrays. The static estimate remains separate. Actual dynamic speed, endogenous returns and empirical validation are unavailable.
