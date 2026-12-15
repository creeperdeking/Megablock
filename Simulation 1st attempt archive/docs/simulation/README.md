# How Megablock simulates a city

**Current model** · Use the developing turn with **Fractional + spillback + adaptive routes** and shopping feedback. See [full-turn stopping study](validation/stopping.md) for the latest comparison. Discuss any older model with the user and obtain agreement before running it. Historical results retain their original method.

**Temporary demographic pause** · Immigration, aging, births and deaths are paused. Local moves and departures continue. See [implementation and restoration](demography-pause.md).

**Start with a player decision.** Suppose you add a highway exit between housing and an office district. Which residents gain a feasible job? Which firms can recruit? Can those workers still afford a nearby home after rents respond? The game estimates these changes statistically over two-year turns.

```mermaid
flowchart TD
    Player[Roads, exits and zoning] --> Opening[Opening map and stocks]
    Opening --> People[Read age profiles and prepare workforce]
    People --> Costs[Reachability, parking and travel costs]
    Costs --> Jobs[Hiring by skill and sector]
    Jobs --> Retail[Staffed shops and visits]
    Jobs --> Delay[Commuting and shopping pressure]
    Retail --> Delay
    Delay -->|bounded rounds on fixed stocks| Costs
    Delay --> Review[Independent travel review]
    Review --> Homes[Budgets, sharing and rents]
    Review --> Firms[Business rents and margins]
    Homes --> Changes[Moves, proposals and admissions]
    Firms --> Changes
    Changes --> Close[Reconcile and commit stocks]
    Close -->|next turn| Opening
```

The arrows show dependencies. The [turn sequence](turn-lifecycle.md) gives the actual priority order. A building permitted today may acquire positions at the close. Those positions can be staffed in the next solve.

## Which page answers my question?

| Question | Start here |
| --- | --- |
| What would make an intervention successful? | [Objectives and evidence](objectives.md) |
| Why do the Jobs and Growth panels disagree? | [What a turn measures and when](turn-lifecycle.md) |
| Who lives in a block and what can they spend? | [Demography](systems/demography.md) · [Household economy](systems/household-economy.md) |
| Why did an exit help one district and hurt another? | [Transport](systems/transport.md) · [Employment](systems/employment.md) |
| Why do shops close when residents still want shops? | [Shopping](systems/shopping.md) · [Businesses](systems/businesses.md) |
| Why are homes empty while residents leave? | [Housing](systems/housing.md) · [Migration](systems/migration.md) · [Development](systems/development.md) |
| Which numbers can we justify? | [Assumptions and confidence](assumptions.md) · [Parameter values](parameters.md) |
| What happens in a city of ten million? | [Reference cities and controlled comparisons](validation/reference-cities.md) |
| How are we working toward a ten-minute LA turn? | [Transport optimization blueprint and progress](transport-optimization/README.md) |
| How can we check a change? | [Experiments and regression checks](validation/README.md) · [Limitations](limitations.md) |

## Three distinctions to keep in mind

1. **Potential and realised opportunity.** Thousands of residents can reach the same job. Only one worker-equivalent can occupy it.
2. **Flows and stocks.** The hiring report describes the workforce before development. The closing map includes subsequent departures, construction and closures.
3. **Rule and observation.** The expected work budget excludes new choices above 90 minutes round trip. A mean near an hour is a diagnostic. Faster commutes can be a genuine benefit.

This handbook describes the implemented turn model as of parameter version 1.9.0. The [engineering notes](../traffic/README.md) retain historical experiments. The [scenario registry](../traffic/validation/scenarios.json) is the authoritative list of test contracts. The [project policy](../../AGENTS.md) defines acceptance priorities.
