# Moves, arrivals and departures

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Why are there vacancies without immigration?**

## Inputs

Use surviving age groups, work feasibility, prior retirement waits, housing offers, nearby staffed shops, job tiers and remaining capacity. Household moves, outside admissions and exits have separate ledgers.

## Decision

Workers can leave when every existing compatible workplace is demonstrably unreachable or over budget at free flow. Children accompany these departures proportionally. Competition, a missing estimate or the absence of any compatible employer does not prove a distance exit.

Independent retirees try to stay, then search within ten minutes mean one way of the old neighbourhood, then farther away. A retiree living with relatives participates in the family bid. Housing must be affordable and a staffed shop must be within 1,800 seconds round trip. Carry unresolved retirement need over two committed observations. Preserve the grace period for new retirees and defer cases blocked only by the move allowance.

Outside workers try existing vacancies, then planned positions. The city worker allowance is the greater of 100 or 4% of the larger of jobs and workforce. A final pass can reuse newly released homes without resetting that allowance.

## What to inspect

Check inventory after resident claims, feasible jobs, parking, offer affordability, shortlist competition and closing vacancies separately. The second-pass counts are included in total admissions. Divide admitted workers by the effective participation rate to obtain residents. Their reference mix includes non-workers.

## Tradeoff

A household cannot take an unlimited chain of moves. The local move limit is 10% of residents per turn. Statistical waiting groups and turnover can shift as the population changes.

## Code and evidence

[CommuteOutcomes](../../../src/Model/CommuteOutcomes.cs) · [Retirement](../../../src/Model/Retirement.cs) · [HomeChoice](../../../src/Model/HomeChoice.cs) · [DevelopmentPlan](../../../src/Model/DevelopmentPlan.cs) · [VacancyChain](../../../src/Model/VacancyChain.cs)

GP-042 checks distance exits, GP-074 children and retirees, GP-099 proximity, GP-108 vacancy chains and GP-110 owner and renter waits. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
