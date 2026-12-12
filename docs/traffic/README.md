# Traffic simulation

Use [the repository policy](../../AGENTS.md), the [scenario registry](validation/scenarios.json) and [validation instructions](validation/README.md) for traffic changes. The [migration report](ltm10-migration.md) supersedes the historical engine decision. See [the full weekday evaluation](stage6d-6e-results.md) for the development decision. The [Stage 6F study](stage6f1-6f5-results.md) compares experimental screening models with the LTM and does not replace it. The [Stage 6F.5A load](stage6f5a-results.md) found full-scale exogenous point-queue loading performance limited. The later [C3 estimate](validation/strategic/c3-results.md) is a diagnostic OD delay screen, not a second production solver.

## What runs

[Congestion prices for hiring](congestion-prices.md) covers the optional 6G experiment, its shared road and turn penalties and the metropolitan comparison with 6F.

[Fractional hiring](fractional-hiring.md) explains the optional 14-round turn calculation, the breakdown of employment reversals and the matched congestion tests for economic phases 6E and 6F.

[Office and retail markets](markets.md) describes the six economic layers in **Preview turn**, wage-sensitive matching, shopping capacity and the metropolitan comparison.

[Employment feedback and block history](turns.md) describes the two-year turn, per-block occupancy, the optional qualification experiment, saved expectations and the difference between a preview and a committed result.

The [Job access planning view](job-access.md) compares free-flow opportunities and capacity-constrained employment with and without a daily commute limit. Its optional workplace move is a temporary comparison. The traffic calculations below retain their original demand.

The [congestion estimate and service test](congestion.md) extend job access with work and shopping pressure, expected delays and a one-pass employment response. This separate planning estimate uses no physical arrival credits.

Static demand, saturation and estimated speed use the four assigned buckets. Calculate freezes the assignment for the current city. Run representative weekday starts at midnight with empty links and no parked vehicles. The action runs both legs together. The developer-only OutboundOnly mode omits returns for baseline checks.

`TrafficSimulation.Run` compiles the destination DAG, movements, source queues, outbound profiles and static signal plans once. The worker uses a snapshot of the profiles. `TimeGrid` picks the largest bin-aligned step at or below twenty seconds and every positive-capacity forward and backward delay. Check `TrafficReport.StepSeconds` and `LimitingLink`. Explicit closures have no receiving capacity.

The physical model pools storage across all labels on a link. Pending entries mature at the forward delay. Eligible labels mix in proportion to stock. The allocator applies approach budgets, movement caps and shared receiving supply once before simultaneous commit. Lost service is never reassigned within a step. Backward propagation delays the reuse of space. No road slot includes home identity.

Optional `BoundaryEvent` callbacks run synchronously after commit in deterministic order. EndSeconds is the right endpoint of the physical interval, Vehicles is fractional mass. Admission identifies the first road, Arrival the last, and DirectArrival uses access −1 and no road grant. Destination, purpose (0 work, 1 shopping) and leg (0 outbound, 1 return) identify the ledger. An observer must never mutate physical inputs. Denied offers and internal transfers emit no journey events.

Use discharge per hour and mean storage occupancy for the dynamic overlays. Clock scrubbing only reads completed arrays. The static estimate remains separate. No validated dynamic speed estimate or independent travel-time calibration is available.

## How a weekday works

Pass `mode: TrafficMode.ActivityDay` to `TrafficSimulation.Run`. The app requests the cold day explicitly. The API keeps the previous preview default for existing callers. Every run starts empty and stops no later than midnight. End stocks and unpaid requests are reported at cutoff and never seed another day. There is no finite household fleet or trip chaining.

1. Compile legal destination-policy paths in both directions. Exclude unsupported tours before scheduling. Same-block journeys are reported separately. An explicit direct grant uses no road capacity. Work uses one key per tour and absolute departure day, shopping one per tour and absolute departure bin.
2. Integrate the normalized outward profiles into persistent source records. A FromWork share requests a return for that departure day. Shopping shifts its exact bin by the configured integer hours. A cold request belonging to a previous day counts separately. A credit is a request and has no physical mass.
3. Before physics, pay only the lesser of matching unpaid credit and previously parked stock. Use the legal activity-to-home access split. Never pay again when these released vehicles wait for road space. Work and shopping cannot borrow each other's parking. Both legs compete simultaneously for the existing green, node and link budgets.
4. Commit actual grants once. Split each external grant proportionally among its waiting contributors, retaining denied shares. At a direct completion the cohort is known. At a road sink only destination, purpose, leg, arrival link and interval are known. Group outward completions and divide among eligible outstanding claims proportionally. No home or cohort identity travels along a road.
5. The earliest possible step follows the descending destination DAG. For each link use the maturity calendar's snapped Skip + 1 and take the minimum sum across continuations. A prescribed zero-service interval can delay eligibility further. For a single mandatory first movement its prescribed service also bounds the mass eligible by each tick. No static connector time is added. A closure ending partway through a step can permit a grant that step. This is a feasibility bound, never a prediction of which vehicles were delayed. New parking only funds later intervals.
6. Reconcile physical pending and eligible mass, source records, assigned arrivals and credits. Unassigned roundoff stays in the destination and purpose pool for retry. A material lack of claims fails the run. Positive stock is carried without a deletion cutoff.

## Reading results

`TrafficReport.Scheduled` counts both physical leg offers. `Activity.Total.Offered` counts the unique outbound journeys used in the tour balance. `Activity.Total` spans the entire run. `Flows[purpose][absoluteBin]` stores interval increments, `Inventory[absoluteBin]` is end stock. Source and sink grant diagnostics are cumulative. Sink access index is four times the final link plus twice the purpose plus the leg. The map, time integrals and keyed arrival arrays cover the recorded 144 bins. EndSeconds is absolute and Step is zero-based.

Live mass comprises outward queue and road, parked and unassigned, then return queue and road. Start live mass plus new outward offers equals end live mass plus home completion increments. Initial unpaid plus due equals paid plus final unpaid plus excluded prior requests. FutureDue is outward mass whose schedule has not yet requested return, including journeys still en route. Neither future requests nor overdue credits are vehicles. Timing by home at an activity is a statistical estimate. Home sink completions are exact by destination and purpose, without a fabricated workplace or cohort identity.
