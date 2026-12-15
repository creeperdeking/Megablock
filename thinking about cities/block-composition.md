# Zoning a metropolitan block

Design proposal for discussion. The current map still uses the saved block drawings.

## What should the player decide?

Imagine a neighbourhood along a new railway line. The player wants to allow more housing around the stations, keep some room for shops and protect nearby industrial land. They should be able to do that at the zoom level where they can see the whole line.

I would keep the block as the unit of planning. The player can paint a policy across many blocks, see the change in permitted capacity for the whole selection and then inspect individual locations. A named preset saves a combination of settings. Editing that preset should only change the map where the player explicitly applies it.

## Two controls to try

1. **Intensity** sets the maximum total floor area across the block. The map can offer a few density steps and show the actual quantity in the preview. Internally, divide permitted floor area by gross block area to get a floor area ratio.
2. **Mix** divides that capacity among homes, shops, offices, industry and services. A flexible share could allow several uses to compete for the same space. Start with named presets such as Residential, Main Street, Employment Centre and Industrial. Offer one editable bar for custom mixes, with no lot drawing.

For example, one 768 m square has about 590,000 m² of land. At a gross floor area ratio of 0.5 the block permits about 295,000 m² of floor space. A Main Street preset could reserve 70% for housing, 10% for shops and leave 20% open to either use.

| What the plan allows | Floor area at full build-out |
|---|---:|
| Housing only | 206,438 m² |
| Shops only | 29,491 m² |
| Either housing or shops | 58,982 m² |

These are illustrative permissions. Unused capacity may stay empty. The flexible portion can be used once. Gross density already includes the effect of land consumed by local streets, so there is no need to draw them or deduct their area again.

The design choice worth testing first is **how much the player should prescribe**. Fixed shares let the player protect industrial or retail space. Fully flexible mixed zoning lets different neighbourhoods develop differently under the same plan. Both fit the same representation. I would start with presets that offer both cases and see whether custom percentages add useful decisions.

## Keep three things separate

| Layer | Example | What changes it |
|---|---|---|
| Permission | Housing may use up to 265,421 m² in the example | The player rezones the block |
| Buildings | Occupied and vacant dwellings, shops and workshops | Construction, conversion or demolition |
| Use | Residents and jobs at the location | Households and businesses move or change |

Rezoning should preserve existing buildings and occupants. If a new limit falls below existing development, show the excess and constrain future building. Keep demolition as a separate action. A new road can make a location more useful without altering its zoning.

## What LA can tell us

In the local LA 2019 map, 6,246 of 12,726 placed blocks have both more than 100 homes and more than 100 primary jobs. That illustrative threshold shows how often substantial housing and employment coexist at this scale. Among the 3,724 blocks using the same Local Mix drawing, the 10th to 90th percentiles span about 151–692 homes and 49–333 jobs.

Those observations come from the placement source counts. They tell us what was there, with no direct measurement of permitted capacity, vacant business space or legal land uses. Preserve those inputs independently of any later zoning estimates. A single template should never set the actual number of inhabitants or jobs at every location.

## First playable experiment

- Keep the existing street, highway, ramp and infrastructure tools. Use the block perimeter for regional access. Internal streets can stay graphical until they affect a metropolitan decision.
- Try one map operation that changes the permitted intensity or mix on existing blocks **in place**. The current stamp replaces a placement and could lose its imported counts. Give rezoning its own undoable edit.
- Preview the change for the selected area in floor space by use. Avoid promising a number of new homes or jobs until dwelling sizes and business space requirements have a model.
- Compare two ways of adding the same amount of permitted housing in LA, one near employment centres and one at the fringe. The first prototype should show the difference in access and how long each map update takes. Later, measure the development and travel response separately.

The first experiment can run on one small record per block. It needs no generated lots, internal street network or mandatory subdivision of the regional grid.
