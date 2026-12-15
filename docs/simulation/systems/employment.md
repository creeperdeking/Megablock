# Employment and congestion feedback

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Which workers can actually obtain compatible jobs?**

## Inputs

[Demography](demography.md) supplies workers by home and skill. Active positions have sector and skill requirements. Hiring reads expected costs, the wage offer, parking availability and any prior one-turn preferences.

## Decision

Allocate fractional workers across jobs within the inclusive 5,400-second work budget. A worker can take a position at or below their skill. Office and ordinary slots compete within tier limits. A saved preference is checked again for feasibility and capacity. The fractional spillback method updates assignments and routes with fixed stocks for up to 30 rounds. Other methods have different limits.

An available job also has to be worth taking. A worker compares its pay after expected commuting time with the local pay for their own skill. Reservation pay is uniformly distributed from 85% to 100% of that reference. An hour of travel costs 35% of an hour of offered pay, scaled by attendance. At 80% attendance, a 90-minute trip to a job paying the local average leaves 94.75% of gross pay, so 65% would accept. This comparison never deducts time from cash wages.

Workers bid only for offers they can accept. For example, if 65 out of 100 would take either of two distant jobs, those employers compete for the same 65 applicants. The other 35 can apply to openings with higher pay after commuting costs. The payroll calculation checks accepted offers a second time. See [pay-aware bidding](../validation/pay-bids.md).

Since version 1.8.0, Preview turn and Next turn target 64 offers per home and skill in large first auctions. They keep high-weight offers and sample smaller ones using a stable draw for each home and slot. The target does not cap employment, job access or the final number of destinations. If workers still have a viable vacancy, one more auction considers all their remaining options before exchanges and road grants. The same wage and capacity limits apply throughout. [GP-166](../../../tools/la-preview/benchmark/live-contracts.md) covers the performance tradeoff and potential changes to shopping and convergence.

Version 1.9.0 groups compatible bids on the first pass of the second auction. With more than 1,500 simulation areas, the turn builds workplace districts once from free-flow roads. Every member must be within ten minutes of every other member in both directions and within four block widths. Ineligible pairs can leave more than 1,500 districts. Smaller cities retain individual bids.

A home bids jointly only for open positions in the same district, skill tier, office category and wage premium. All positions must be accessible to that home at current prices, with at most five minutes between the shortest and longest daily commute. The least attractive member sets the group's willingness limit. Group and individual demand compete for the same vacancies. Accepted amounts return to individual sites before road checks. Remaining workers can bid for individual openings. No workplace or home moves on the map.

This can change which nearby workplace gets a particular commuter, and therefore which roads carry estimated demand. The first turn using 1.9.0 recomputes expectations from earlier versions. [GP-171](../../../tools/la-preview/benchmark/live-districts.md) records the current profile and limitations.

From the opening forecast onward, each skill group bids for a share of the same roads. A worker needs capacity on both legs. If a ramp can support only half the proposed traffic, each bid through it gets at most half. Unused job openings go back to applicants with spare road capacity. The turn rechecks pay, then calculates actual payroll estimates and shopping demand from accepted work only.

Large delay surprises still slow route changes and voluntary turnover. [10G and 10H](../validation/corridors.md) replaced the [earlier](../validation/labour.md) automatic deferral of new hires on changing routes. The road calculation allows one ten-minute interval of planned waiting. Congestion at signals, the interaction with shopping and storage limits can add more delay in the independent review.

The independent review reprices the assignment on its own traffic. Jobs that exceed budget at review stay visible. The five-observation economic stability check also requires the final review to pass before stopping early. Since version 1.4.0, at most 1% of filled jobs may exceed 90 minutes after repricing. The worker-weighted mean of the sum of absolute outward and return prediction errors must be strictly below 120 seconds. Hiring still requires an expected daily commute of at most 90 minutes. All capacity and unresolved demand checks still apply.

## What to inspect

Compare eligible opportunities with filled jobs, unmatched workers, vacancies and unresolved quantities. The unmatched total includes workers for whom even the best feasible offer pays too little. Neither low pay nor competition causes an automatic departure. Only the free-flow distance and connectivity screen can establish a worker exit. Jobs created in development enter the next turn's hiring pool.

## Tradeoff

The bounded solver can leave avoidable mismatches. Comparing only the mean commute omits unmatched residents. The monitor observes the housing and employment estimates, without running development inside each round.

## Code and evidence

[Qualifications](../../../src/Model/Qualifications.cs) · [WorkAccess](../../../src/Model/WorkAccess.cs) · [Market](../../../src/Model/Market.cs) · [ReservationWages](../../../src/Model/ReservationWages.cs) · [PayBids](../../../src/Model/PayBids.cs) · [FractionalHiring](../../../src/Model/FractionalHiring.cs) · [CorridorBudget](../../../src/Model/CorridorBudget.cs) · [EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs) · [EconomicStability](../../../src/Model/EconomicStability.cs) · [CommuteOutcomes](../../../src/Model/CommuteOutcomes.cs)

GP-061 checks skill matching, GP-081 fractional spillback and GP-090 economic stability. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
