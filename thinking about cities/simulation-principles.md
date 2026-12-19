# Simulation design principles

**Design direction · 16 December 2026**

Megablock should help players understand how their decisions shape housing costs, prosperity, decline and transport across a metropolitan region from 1860 to 2060. See the [game goals](../game%20goals.md).

**Use the simplest abstraction that preserves the consequences of a player decision.** A player should be able to predict the broad effect of an intervention, inspect what happened and understand why two neighbourhoods responded differently. A designer should be able to describe a test that would expose a bad result.

## Four questions for every mechanism

1. What urban phenomenon are we trying to reproduce?
2. What is the simplest mathematical abstraction capable of reproducing it?
3. What controlled experiment would demonstrate whether it works?
4. What useful lesson should the player be able to learn from it?

Write down the expected outcome before running the experiment. When the result is surprising, identify the assumption responsible. Add detail when a specific failure prevents the player from learning something important. Keep the failing example as a test for the revised model.

## Represent the effects of hidden differences

Two employment centres with identical symbols and job counts can contain very different jobs. Workers also differ in ways the map cannot show. For the foreseeable future, leave qualifications, personal preferences and individual job quality implicit. A simple aggregate rule can represent their combined influence on how far people travel for work.

This is a deliberate design choice. Every extra interaction creates more possible explanations for an outcome. If a change in employment could equally be caused by an unseen preference, a skill mismatch or a bridge closure, both the player and the designer have a harder time understanding the bridge.

## The commuting example

**Assume a broadly stable metropolitan distribution of one-way commuting times, with a long-run mean near 30 minutes.** This is a game abstraction inspired by [Marchetti’s discussion of daily travel time](https://pure.iiasa.ac.at/4071/1/RR-95-04.pdf). The original observation concerns overall daily travel. The one-way commuting target is our modelling choice. Allow individual journeys, workplaces and neighbourhood averages to vary.

The central question for transport planning is **what can people reach in the time they are willing to spend travelling?**

A faster connection might let a household live in cheaper housing and reach a better-paying job while commuting for the same amount of time. An employer might draw from a larger workforce. When congestion worsens, people may travel shorter distances and lose opportunities. Average commuting time alone would miss both effects.

Keep three quantities distinct in calculations and on the map.

- **Reachability** measures which homes, jobs or services can be reached within a stated time. A 45-minute inspection window is a way to explore the map.
- **Allocation** measures where workers actually go. Count each worker once, respect available positions and show any unfilled jobs or unmatched workers. Inspect the distribution of journeys in both directions, from a home and from a workplace.
- **Economic value** concerns the choices people gain or lose. A count of reachable jobs is a useful first measure of access. Claims about wages, housing costs or living standards need a model that can produce those outcomes.

### A simple prediction we can test

On a flat, uniform plain with direct travel, the radius reachable in time `t` is `speed × t`. Halving speed halves the radius and quarters the area. At uniform job density, roughly a quarter of the opportunities remain within reach. This prediction applies away from map edges and barriers.

The traffic lab uses `exp(−t/τ)` with **τ = 15 minutes** for both movement geometries. On an unbounded uniform plane the growing number of opportunities in successive rings gives a commute-time distribution proportional to `t × exp(−t/τ)`. Its mean is `2τ`, independent of speed. This illustrates how stable travel times and changing access can coexist.

Allow a small, isolated labour market to have shorter commutes. When an administrative boundary cuts through a larger market, check which opportunities have been left off the map before changing the time scale. See [commuting and city size](commuting-and-city-size.md) for real communities and a controlled experiment.

## Test what a player can change

Use the [standard city form tests](city-form-tests.md) when comparing commuting rules. Start with linear, circular and polycentric cities. The single downtown and uniform plane are controls. Check the same geography before and after a change, including the share of workers with no job in reach.

| Controlled experiment | Expected behaviour |
|---|---|
| Change speed across a uniform city | Commuting distances and reachable opportunities change substantially. The long-run time distribution stays broadly stable. |
| Restrict the only bridge between two districts with local alternatives | Fewer workers cross the river. Employers lose access to part of their workforce. Restoring the bridge reverses the effect. |
| Cut the last connection to a district | Trips across the cut disappear. Any shortage of workers or jobs remains visible, even if the remaining commutes average 30 minutes. |
| Permit more homes near jobs and compare with the same zoning change on the fringe | The player can inspect differences in access, development decisions and housing outcomes, including why a developer chose to wait. |

Use the [traffic lab](../tools/traffic-lab/README.md) for small, repeatable experiments. Compare before and after with the same starting city, units and colour scales. Check the distribution and the places that changed alongside the metropolitan average. A calibration that conceals the effect of closing a bridge has failed, even if it reproduces the target mean.

Test a simple version on a full-size Los Angeles map early. Measure its cost before adding interacting systems. Apply the same discipline to [zoning and development](block-composition.md), household formation, commercial demand and industry. Each added mechanism should earn its place by improving a decision the player can understand and influence.
