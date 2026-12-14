# City simulation

Start with the [simulation handbook](../simulation/README.md) for the current model, turn sequence, parameters and limitations. The engineering notes below include earlier models and controlled comparisons.

Open **City simulation** and choose **Preview turn** to review the next two years. **Next turn** uses a matching preview or calculates a new one. The map shows estimated travel costs and pressure on roads and signals. It does not measure vehicle movement.

**Traffic settings** groups participation, workplace attendance, shopping frequency, departure profiles, car shares, occupancy and travel times. Changes invalidate any preview. Saved turn reports retain the assumptions used when they were calculated.

See the [turn guide](turns.md), [project policy](../../AGENTS.md) and [validation registry](validation/scenarios.json).

On the map, use **Highway** to draw a road, then **Exit** to connect it to block boulevards. [Highways and exits](highways.md) explains spacing, capacity and the effect on planning turns.

Choose **Preview turn → Business** to inspect [labour, customers and operating viability](business.md) and [office and retail rents and margins](business.md#office-and-retail-rents-9d). The **Growth** tab shows openings, closures and the reuse or removal of vacant workspaces.

## Reading the map

After **Preview turn**, use **Access** for commuting and road pressure, **Growth** for construction and changes in residents or jobs, **Business** for offices and retail, and **Housing** for budgets, vacancies and rents. Each group remembers its last layer while you explore the preview.

The legend shows ten colour bands. Hover a band to read its interval. Percentage maps for housing, reach and visits use a fixed 0–100% range. Office counts, budgets, rents and market indices use the range in the current preview. Check the numbers when comparing different turns. Lower costs have lighter colours. A uniform value gets one swatch. Missing data and categories such as homes at risk have separate keys.

## What runs

[Spillback with adaptive routes](spillback.md) explains directional storage, estimated queues, midnight limits and the optional combination with fractional hiring.

[Bounded work queues](work-queues.md) covers the optional ten-minute waiting allowance, the peak wait inspector and the matched comparison with strict shared capacity.

[Shared capacity and adaptive routes](network-hiring.md) explains the adaptive routing default and comparison methods, the Work capacity layer, and the 6H employment and commute results.

[Congestion prices for hiring](congestion-prices.md) covers the 6G test control, its shared road and turn penalties and the metropolitan comparison with 6F.

[Fractional hiring](fractional-hiring.md) explains the 14-round test control, the breakdown of employment reversals and the matched congestion tests for economic phases 6E and 6F.

[Office and retail markets](markets.md) describes the six economic layers in **Preview turn**, wage-sensitive matching, shopping capacity and the metropolitan comparison.

[Households and qualifications](households.md) describes the 7A–7B cohort projections, five-level hiring, indexed earnings and income groups.

[Household budgets and housing](housing.md) describes the 7C–7D spending limits, dwelling sizes, vacancy estimates and local housing gaps.

[Asking rents and affordability](rents.md) describes the 7E bid estimates, price adjustment and how to separate competition, missing sizes and price barriers.

[City growth](development.md) explains how to zone blocks, see changes on the map and interpret moves, construction and the removal of persistently vacant housing.

[Employment feedback and block history](turns.md) describes the two-year turn, per-block occupancy, the original qualification experiment, saved expectations and the difference between a preview and a committed result.

## Archived traffic tools

The local Git branch `codex/archive-traffic-diagnostics` contains the separate traffic assignment, physical weekday simulation, research estimators, free-flow comparison tools, temporary job moves, service tests and averaging experiment. It includes their tests, benchmarks and documentation. These tools never determined a turn. Historical results here refer to that source.

To inspect the archived code without changing your working files, run `git show codex/archive-traffic-diagnostics:docs/traffic/README.md`. To recover a separate copy of the source and tests, use `git archive --format=zip -o traffic-diagnostics.zip codex/archive-traffic-diagnostics -- src tests docs tools Megablock.csproj project.godot scenes`. The branch is local and does not back up live map saves.
