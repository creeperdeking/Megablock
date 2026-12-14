# Household economy

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**How much can each group afford to spend on housing?**

## Inputs

The census combines local ages, family structure, skill-specific wages, income support, retirement income and the prior committed income history. Shopping and attendance determine essential costs.

## Decision

New income receives 40% weight when previous income exists. Separate current resources from smoothed income. Reserve goods for every person and travel for attending workers. The housing bid is bounded by both remaining cash and 30% of permanent income. A household with portable retirement equity adds its allowance after the cash check.

Families pool resources. A couple may host one retiree or up to two working-age relatives, including adult children over 34. Roommate pairs and trios split rent equally, so the lowest individual budget limits the bid. See the [formation schedule and age assumptions](../../traffic/housing.md). Owner and renter groups make separate bids. A retired couple receives at most one owner allowance.

A cheaper local rental can prompt existing residents to form more households even at constant population. The next turn compares the lowest suitable committed rent with each adult’s own housing limit. The [rent response](../../traffic/housing.md#more-demand-from-existing-residents--gp-153) is strongest near that limit. Sharing increases only where the shared arrangement passes its affordability test. If both choices are unaffordable, existing excess sharing can persist. Previewing a turn repeatedly does not compound the adjustment.

## What to inspect

Compare income bands, essential shortfall, housing limit, equity and flexible spending. Across each complete census, cash plus essential shortfall plus housing credit equals goods plus travel plus housing limit plus flexible spending. Higher credit cannot fund travel.

## Tradeoff

These are statistical budgets in medium daily wages. Income bands do not represent accumulated wealth. Homeownership is split statistically each census. No deed or debt is tracked.

## Code and evidence

[Households](../../../src/Model/Households.cs) · [HouseholdBudget](../../../src/Model/HouseholdBudget.cs) · [SharingResponse](../../../src/Model/SharingResponse.cs) · [ChoiceMarket](../../../src/Model/ChoiceMarket.cs)

GP-063 checks cash balances, GP-103 shared living, GP-104 sharing responses and GP-110 owner support. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
