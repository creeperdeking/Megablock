# Demography

[Handbook](../README.md) · [Turn sequence](../turn-lifecycle.md) · [Assumptions](../assumptions.md)

**Who lives here when employers start hiring?**

## Inputs

Each placement has a resident count and may have its own age and sex profile. The [reference schedules](../../../tools/age-pyramid/src/usSchedules.json) cover calendar years 1860–2060. Schedule lookups clamp to the available range.

## Decision

The [temporary pause](../demography-pause.md) currently keeps the opening age shares, advances the profile date and blocks immigration. The following describes the enabled mechanics.

Apply annual fertility, mortality and ageing twice. Keep both steps on the opening population scale so deaths in the second year include eligible newborns. Record births and deaths separately. Available workers cannot exceed residents aged 18–64. Local participation and skill overrides can change the mix.

New arrivals use the reference pyramid for their arrival year. Within-city moves and exits change the local age composition. The next turn inherits this blend.

## What to inspect

Compare opening and closing residents against births minus deaths, outside arrivals minus exits and net local moves. Local moves sum to zero citywide. Natural growth can produce crowding without permission to add homes.

## Tradeoff

The model retains age shares instead of individual family histories. Calendar-year reference inputs do not guarantee that the resulting city follows the reference population.

## Code and evidence

[PopulationStructure](../../../src/Model/PopulationStructure.cs) · [PopulationProfile](../../../src/Model/PopulationProfile.cs) · [BlockStock](../../../src/Model/BlockStock.cs) · [CommuteOutcomes](../../../src/Model/CommuteOutcomes.cs) · [DevelopmentPlan](../../../src/Model/DevelopmentPlan.cs)

GP-075 checks the annual schedules. GP-074 checks family exits and the reference mix of immigrants. See the [scenario registry](../../traffic/validation/scenarios.json) for the full contracts.
