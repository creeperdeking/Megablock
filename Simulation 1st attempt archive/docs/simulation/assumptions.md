# Assumptions and evidence

[Handbook](README.md) · [Parameter reference](parameters.md) · [Model source](../../src/Model/SimulationParameters.cs)

## How to read a number

The [reference](parameters.md) lists the compiled values. Each row gives the role, unit and type of evidence. Confidence describes the justification for using a number in this game. It is not a statistical confidence interval.

| Class | Origin and confidence | How to challenge it |
| --- | --- | --- |
| Rule | Explicit game rule or classification convention. High confidence about the intended rule, no claim of empirical accuracy. | Discuss the design and test both sides of the boundary. |
| Proxy | Data-informed approximation. Moderate confidence in the reference context, lower when applied to another year, location or household type. | Check geography, year, denominator and whether the model quantity matches. |
| Estimate | Provisional model coefficient or calibration. Low confidence outside tested cases. | Change one mechanism at a time and inspect local and citywide consequences. |
| Default | Initial city setting. High confidence in the software default. Actual scenarios can differ. | Read the turn's Traffic record including curves. |
| Numerical | Computational approximation or stopping criterion. Accuracy depends on the workload. | Hold behaviour fixed and check whether decisions change when precision varies. |
| Diagnostic | Review convention. Useful for investigating anomalies, with no authority over individual choices. | Examine the distribution, the denominator and selection effects. |
| Legacy | Historical control. Relevant only to a comparison using that model. | Check that the selected policy matches the old experiment. |

## Where the assumptions come from

| Reference group | Basis and most important caveat |
| --- | --- |
| [Population](parameters.md#population) | [Age schedules](../../tools/age-pyramid/src/usSchedules.json) for births and deaths, plus [formation assumptions](../traffic/housing.md). The LA-inspired sharing rates are broad approximations. The parameter index contains household coefficients. Annual schedules remain data. |
| [Traffic](parameters.md#traffic), [Roads](parameters.md#roads), [Parking](parameters.md#parking) | [Travel assumptions](../traffic/turns.md), [signals](../traffic/signal-timing.md) and [highways](../traffic/highways.md). Speeds, service and parking curves are game estimates. Road geometry and zone parking ratios come from the scenario. |
| [Labour](parameters.md#labour) | [Reservation pay and coordination](validation/labour.md). The 85–100% range is a game rule. The uniform distribution, local pay benchmark and response to delay shocks are modelling assumptions. |
| [Employment](parameters.md#employment), [Markets](parameters.md#markets) | [Qualification profiles](../traffic/households.md) and [agglomeration](../traffic/markets.md). Skill vectors are relative weights, in ascending order. The work budget is an inclusive round-trip rule. |
| [Households](parameters.md#households), [Housing](parameters.md#housing) | [Housing choice](../traffic/home-choice.md), [joint decisions](../traffic/joint-choice.md) and [retirement equity](../traffic/business.md#retirement-housing-equity-gp-110). The owner share has a local reference. The amount of portable equity is a calibration guess. |
| [Businesses](parameters.md#businesses), [Development](parameters.md#development) | [Operating margins](../traffic/calibration.md), [9E](../traffic/business.md#business-decisions-9e-gp-111) and [growth](../traffic/development.md). A healthy surplus is a calibration check. It is not guaranteed to any site. |
| [Solver](parameters.md#solver), [Review](parameters.md#review) | [Economic stability](../traffic/economic-stability.md) and [turn reporting](../traffic/turns.md). A stable numerical answer can still represent an unsuccessful city. |

A **wage** is one medium-skill base day's pay. A rent of 0.18 equals 18 on a display indexed to 100. Household budgets are per housing group per working day. Business rent is per job space per working day. Land rent divides occupied residential rent by gross land area. The economic model has no cash settlement ledger. Fractions use 0–1, city percentages use 0–100, time costs use seconds and floor area uses m².

## Where a run gets its values

1. [SimulationParameters](../../src/Model/SimulationParameters.cs) holds typed, read-only assumptions grouped by system. The solver reads those fields directly. Derived values such as per-visit contribution stay beside their equations.
2. [TrafficSettings](../../src/Model/TrafficSettings.cs) supplies the map's editable settings, including the actual departure curves. Map, templates, zone designs, local skills and historical stocks stay separate. A model version does not identify a city.
3. [TurnSnapshot](../../src/Model/BlockStock.cs) selects the policy and freezes the city inputs. Live development uses Equity, which includes vacancy chains and subdivision. The older Legacy, Smooth, Subdivide and VacancyChains policies support controlled comparisons. Profitability decisions, responsive sharing and the network solver have separate switches.
4. [SimulationRecord](../../src/Model/SimulationRecord.cs) captures the catalogue, effective traffic settings and policy flags. New turn summaries store it in `lastTurn.parameters`. Find the same record in the archive's `outcome.json` or read `EmploymentFeedback.Parameters`. A missing field on a historical turn means unknown. Loading a report leaves the running model untouched.
5. The model hash covers the sorted grouped **values**. It excludes explanatory prose, method flags, city overrides, age data, scenario files and executable code. Compare those separately. The saved version identifies the intended interpretation. Rebuilding an old calculation requires its corresponding code and inputs.

## Changing a parameter deliberately

The configuration is compiled. There is no live tuning menu or mutable global override. This protects a preview from a concurrent parameter change. To experiment, work on an isolated revision, preserve the original scenario, change one assumption and state the expected player-visible consequence first. Use distinct result directories.

Version 1.0.0 records the pre-existing rules. For future releases change the version alongside intentional model changes. Document the reason, affected units and comparison in the registry. Keep the old control and evidence accessible. See [validation](validation/README.md) for exporting the reference. Never refresh the historical digests simply to clear a failing test.

Structural choices such as the two-year calendar, two observations before demolition, age-band boundaries, the algebra of the rent curve, precise numerical safeguards and archive formats remain in the implementing code. Reconsider them with their dependent rules as a unit.
