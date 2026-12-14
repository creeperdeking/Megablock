# Shopping and services

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Can residents obtain retail services?**

## Inputs

Residents generate visit demand from the city shopping rate. Staffed retail, active floor area, parking, the shopping cost table, prices and variety determine possible destinations.

## Decision

Concentration improves variety and can reduce basket prices. Allocate visits subject to staffing, floor and parking limits. The developing model allows two visits per employee per day. At most 0.5 visits per m² of active retail floor can be supplied. Each developing round updates destination choice from the shopping departure and return curves. Wages, basket prices and variety stay fixed during the turn. Road admission follows store allocation. Only the admitted car share contributes to traffic pressure.

For example, suppose a store receives 200 visit requests, half by car with one shopper per vehicle. At closing time a link on the way home can carry 50 vehicles, and work already accounts for 20. The model admits 30 shopping vehicles each way. The store receives 130 visits and the households record 70 unmet visits. A missing return slot blocks the entire car tour.

Development looks separately at unmet demand and visits that might switch to a better offer. A proposed shop cannot use the same visit twice to justify expansion.

## What to inspect

Read requested, served, unmet and unresolved visits, plus capacity use. The road denial count is a subset of unmet visits. Earlier reports without a breakdown leave it unmeasured. A retiree's 30-minute test measures potential access to a staffed shop. It does not reserve a guaranteed visit. An unserved need still costs the household a provision for groceries.

## Tradeoff

The staffing limit and sales support threshold answer different questions. A fully staffed shop can serve two visits per position. A shop needs 1.5 visits per active position for the basic sales support test. Actual profit also depends on wages and rent.

## Code and evidence

[Road admission](../../../src/Model/ShoppingRoads.cs) · [Market](../../../src/Model/Market.cs) · [Parking](../../../src/Model/Parking.cs) · [Business](../../../src/Model/Business.cs) · [Retirement](../../../src/Model/Retirement.cs) · [HouseholdBudget](../../../src/Model/HouseholdBudget.cs)

[GP-129 through GP-131](../validation/shopping-feedback.md) check destination choice, road denials and recovery. GP-045 checks limited shopping capacity and GP-095 competition for customers. See [market assumptions](../../traffic/markets.md). See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
