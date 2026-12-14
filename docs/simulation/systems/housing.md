# Housing, sharing and location

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Why might someone accept a longer commute?**

## Inputs

Read the built dwellings by size, available floor area, previous committed asking rents, accessibility, household bids and prior sharing response. Compact homes are under 50 m². Family homes begin at 80 m².

## Decision

Apply bounded adjustments to age-based sharing. At each size, higher bids compete for the smallest acceptable unit. The marginal portion of supply and a location comparable contribute to the rent target. Vacancy lowers the influence of outside bidders. With a previous quote the live ask moves 35% toward the target per committed turn.

Households compare staying, changing employer and moving with compatible work. They value floor area, rent, local shopping and time. Commuting costs 35% of hourly pay per attending earner. The moving cost spreads one month of destination rent over two years.

## What to inspect

Separate structural shortage, being priced out before competition, additional lost fit and actual moves. The occupancy diagnostic divides residents by occupied dwellings. Latent demand counts additional households under favourable rents. Effective demand is the subset estimated to afford independence at the latest local rents. Missing comparisons appear as unmeasured or partial. The [housing indicators](../../traffic/housing.md#occupancy-and-additional-demand-gp-152) describe the assumptions and timing. Residential land value sums occupied housing rent per gross m² of land.

## Tradeoff

A block can have homes available in the wrong size. A quote is an estimated ask. A successful statistical fit does not execute a lease. Joint choices use bounded employer lists.

## Code and evidence

[Housing](../../../src/Model/Housing.cs) · [RentMarket](../../../src/Model/RentMarket.cs) · [ResidentialValue](../../../src/Model/ResidentialValue.cs) · [SharingResponse](../../../src/Model/SharingResponse.cs) · [HomeChoice](../../../src/Model/HomeChoice.cs) · [ChoiceMarket](../../../src/Model/ChoiceMarket.cs)

GP-066 checks rent competition, GP-087 the housing tradeoff, GP-088 job and home choice and GP-107 subdivision. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
