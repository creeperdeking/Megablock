# Office and retail decisions

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Why did firms expand, move or close?**

## Inputs

Use staffed positions, estimated payroll, actual allocated visits, effective labour, nearby office staff, potential customers and committed commercial asks. Zoning, built premises and active jobs are separate quantities.

## Decision

Office output uses base payroll, local productivity and the output multiplier. Retail contribution uses served visits. Divide value added less payroll by active positions and subtract the sector ask. An unstaffed active position still incurs rent. Empty land has no realised margin.

A positive full-use forecast is required for expansion. An established sector also needs a positive current margin. Two successive losses can withdraw up to half of current positions, bounded by the previous losing stock. Independent persistent staffing or sales shortfalls can be larger. Overlap counts once.

Look for connected profitable sites in the same sector. Transfer positions backed by compatible incumbent workers first. Remaining moves may use independently supported proposals. The rest close.

## What to inspect

Use the Business margin layers for opening performance. In Growth, compare gross openings and closures, positions relocated, WithStaff, and additional loss-driven cuts. A move counts once at each end. In the 2010 Uniform zoning experiment, 81,004 loss-related cuts included about 60,604 that were already unsupported.

## Tradeoff

Catchments overlap. Forecasts assume full use. Staff estimates rely on the largest recorded assignment per skill and final hiring happens next turn. No individual company pays a bill or finances construction.

## Code and evidence

[Business](../../../src/Model/Business.cs) · [BusinessRent](../../../src/Model/BusinessRent.cs) · [BusinessDecisions](../../../src/Model/BusinessDecisions.cs) · [DevelopmentPlan](../../../src/Model/DevelopmentPlan.cs)

GP-094 checks access, GP-097 rent quotes, GP-100 calibration and GP-111 loss persistence, recovery, transfers and rewind. See [the worked example](../../traffic/business.md#uniform-zoning-with-both-changes-gp-112). See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
