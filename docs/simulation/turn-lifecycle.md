# What happens when you advance two years

During the [temporary demographic pause](demography-pause.md), stage 2 keeps age shares fixed with zero births and deaths. Development step 4 ends after local allocation and the inventory snapshot. Step 5 is skipped. The sequence below describes the complete mechanics when enabled.

The opening city, the estimates made during a turn and the proposed changes are different objects. A preview owns its calculation. Only a valid commit changes the city.

| Stage | Reads | Produces | Mutation boundary |
| --- | --- | --- | --- |
| 1. Capture | Map, templates, stocks, traffic settings and last committed expectations | [TurnSnapshot](../../src/Model/BlockStock.cs) | Captures inputs and checks that a preview is still current |
| 2. Prepare | Opening residents, age profiles and design supply | Two annual demographic steps and worker supply | Natural change is evaluated once per developing snapshot |
| 3. Screen and price | Connected graph, free costs and previous compatible expectations | Proven distance or connectivity exits, parking allocation, fixed market offers and initial shopping times | Unmatched workers alone do not trigger this exit rule |
| 4. Iterate | Remaining residents, active jobs and cost expectations | [Hiring, shopping and congestion estimates](../../src/Model/EmploymentFeedback.cs) | Feedback rounds keep stocks fixed and update work and shopping costs separately. The economic monitor can estimate housing without committing it |
| 5. Review | Final assignment and its own estimated traffic | Commute distribution, inconsistencies and potential access | A failed review remains visible even at the round cap |
| 6. Census | Skills, earnings, ages and prior committed quotes | [Household groups, budgets, asks and bids](../../src/Model/Households.cs) | Final pre-development census. Income and rent history advance only on commit |
| 7. Develop | Frozen estimates and opening inventory | [Proposed block changes](../../src/Model/DevelopmentPlan.cs) | Shared local quantities are consumed in the order below |
| 8. Commit | Validated changes and the unchanged opening map | Closing stocks, report, expectations and [history archive](../../src/Io/TurnHistory.cs) | Next turn archives the opening city. Previous turn restores it |

## Why the order of development matters

1. Measure business accessibility and quote rents. Repeated losses can withdraw vacancies before households claim them.
2. Consider local housing needs, independent retirees, then joint home and job choices. Finalise retirement departures after family moves.
3. Estimate potential new retail sales. Prepare proposed job tiers and reserve supported transfers with incumbent staff.
4. Allocate local labour to proposals. Take the pre-entry inventory snapshot. Outside workers try existing vacancies, then planned positions.
5. Offer only newly released built homes in one more admission pass using the remaining worker allowance and job inventory. A move cannot start an unlimited chain.
6. Count actual claims. Match remaining business transfers to supported openings. Reconcile proposals with stock limits, persistent surplus, subdivision, demolition and population change.

Several of these stages share the same mutable per-block working quantities. Moving a stage can change which group wins a home or job. Treat changes in priority as policy changes.

## Reading the reports

* **Opening** means the stored city before the turn. The employment calculation already includes natural change and proven worker or child exits.
* **Pre-development** describes wages, employment, travel and sales. Closing residents may include arrivals who had no role in this assignment.
* **Closing** includes transfers, new residents and removed jobs. A 2010 closure first affects ordinary hiring in the 2010–2012 calculation.
* **Forecasts** such as relocation staffing or a proposed job preference are checked against availability next turn. They confer no current employment or visit credit.

For an old result, follow the active previous-turn links and read the archived report before recomputing. New reports include [parameter provenance](assumptions.md). The archive includes opening designs, assignments, cost tables and results. A restored report cannot be committed as a preview.
