# Development and demolition

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**What actually gets built when a player zones land?**

## Inputs

Read zoned capacities, current buildings, active positions, resident claims, affordable housing proposals, labour and sales support and pending surplus from the last close.

## Decision

Zoning permits growth. A developing turn can release up to 20% of zoned capacity per use, bounded by remaining room and demand. Reuse idle workplace space before building. Newly closed positions leave premises available for reuse. Overlapping idle space at two subsequent closes can be demolished.

Housing protects local size needs and a 10% turnover allowance. Persistent eligible vacant family homes can become two equal rentals if both have at least 30 m² and remain below family size. Subdivision requires demand. It preserves floor and parking and adds one net dwelling per split. Remaining persistent surplus is eligible for removal.

## What to inspect

Reconcile active jobs as opening positions plus gross openings less closures. Reconcile dwellings as opening homes plus construction plus net splits less removals. Check natural change and migration separately. Former buildings can be rebuilt under the original zoning.

## Tradeoff

The model uses fractional tranches and overlapping vacancy. It does not record individual buildings or allocate investor capital. A release bound is a ceiling, not construction demand.

## Code and evidence

[DevelopmentPlan](../../../src/Model/DevelopmentPlan.cs) · [HomeDivision](../../../src/Model/HomeDivision.cs) · [Business](../../../src/Model/Business.cs) · [BlockStock](../../../src/Model/BlockStock.cs)

GP-070 checks development, GP-073 vacancy persistence, GP-095 premature demolition and reuse, GP-107 subdivision and GP-072 rewind. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
