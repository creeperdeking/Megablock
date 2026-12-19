# LA as a surface traffic test map

16 December 2026 · [Circulation model](surface-flow.md) · [Street patterns](block-composition.md#street-patterns-for-the-first-traffic-model)

**The first playable test should be a street edit with a visible consequence.** Pick a neighbourhood, change its street pattern or one adjacent boulevard, run exactly the same trips and see where the traffic went. Keep the editor at its existing block resolution. Leave highways visible and editable, with zero traffic exchange. Defer the quadtree, congestion, development and job allocation.

## What we can inspect today

Run this from the repository root with the local LA 2019 opening. It reads the format 3 save and writes a standalone, offline [inspection map](../tools/surface-flow/out/la-inspector.html) under the ignored output directory. The editor has no traffic layer yet.

```powershell
& 'C:/Program Files/dotnet/dotnet.exe' run -c Release --project tools/surface-flow -- data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json --inspect tools/surface-flow/out/la-inspector.html
```

Give each of 12,726 development blocks one synthetic trip split equally between its four corners. Send them towards the four corners of the block with the most imported jobs, (101, 126). All internal streets have identical permeability, all turns are open and every crossing costs one step. The flow runs use the placement footprint only. **The colours measure synthetic flow, with no speed or congestion model.**

Drag to pan and use +, − or Fit to change scale. Select a circulation cell to read its map coordinates and face values. Map up follows the rotated game grid. The following three comparisons isolate different effects.

### Can traffic divert?

**Zoom to edit** compares the same demand before and after removing just the boulevard between (135, 172) and (135, 171). The two local street contributions remain. This is the busiest shared face with an alternative outbound flow at least 12 steps from the target. It is a deliberate sensitivity test.

| From (135, 172) | Before | After | Change |
|---|---:|---:|---:|
| Incoming across all faces | 1,551.57 | 1,546.59 | −4.98 |
| Out through the edited face | 875.42 | 787.79 | −87.64 |
| Out to the left | 676.90 | 759.56 | +82.66 |

The cell also supplies 0.75 local units. The small change in incoming traffic hides a large diversion between exits. This is why the inspection tool needs both a cell colour and individual face readings. In the change view, arrow direction is travel direction. Blue means less flow and orange means more. Arrival totals and crossing times stay fixed. A reduction in flow alone says nothing about whether trips improved.

### Does a busy corridor follow the streets or the destination?

Switch between **Flow before** and **Shifted target**. Only the destination moves, four blocks right to (105, 126). Both runs deliver 10,120 units. Count cells receiving at least 500 units, excluding the four destination cells of each run.

| Destination | Busy cells | In columns 101–102 | In columns 105–106 |
|---|---:|---:|---:|
| Original | 230 | 125 | 2 |
| Shifted | 227 | 2 | 96 |

The heavy band follows the target. At (102, 150), incoming flow falls from 989 to 48. With uniform crossing times, a driver aligned with the target often has only one direction that strictly reduces remaining cost. The single destination and the routing rule both contribute. The map cannot establish that a real boulevard at that location deserves widening.

The [axis experiment](surface-flow.md#why-the-traffic-map-forms-a-cross) isolates the effect with the same four faces, demand and trip lengths. The split between equally short alternatives explains much of the concentration. Test a direction preference on an open grid and a competing boulevard before introducing detours. Keep the disconnected groups outside this comparison.

### Where do streets actually connect?

**Surface connections** is a separate connectivity check. It includes the saved surface sections in purple. The flow solver does not yet traverse them. The highway toggle is visual context in every view.

| Surface representation | Groups containing blocks | Blocks connected to Downtown | Blocks outside |
|---|---:|---:|---:|
| Automatic block perimeters | 129 | 10,120 | 2,606 |
| Perimeters plus 358 saved surface sections | 20 | 10,313 | 2,413 |

The [inspection code](../tools/surface-flow/Inspection.cs) joins street endpoints and frontage contacts on the 384 m infrastructure grid. An independent run of the editor's [RoadGraph](../src/Model/RoadGraph.cs) with only surface sections reproduced 20 groups and 10,313 connected blocks. The other groups contain about 1.91 million imported residents and 454,000 jobs. They can support trips within their own networks. They are outside this particular target's reach. The [earlier LA preparation checks](../tools/la-preview/README.md) included highways.

## What to build next

### 1. Decouple the block from its drawing

Create a versioned conversion on a **copy** of LA. Preserve a stable site identity, position and extent, the seven imported counts, terrain and all infrastructure. Store a street pattern, orientation and any exceptional access restrictions separately from existing development and future zoning. An empty plot can have streets. An occupied plot can have no public through route.

The current [loader](../src/Io/ProjectStore.cs) discards placements whose template is missing. Capture footprints before retiring the drawings. Replace template lookups in [parcel capture](../src/Model/MapParcels.cs), rendering, inspection and the map brush. Edit a site's pattern in place so changing streets keeps the population and jobs. Retain the old reader only at the import boundary. Remove the dependency on the old designs from the converted map.

Check all 12,726 coordinates, each site's counts and the infrastructure geometry, lanes, junctions and exits after reloading. Test undo, discard, switching maps and explicit save. Keep the source opening unchanged until the converted copy passes these checks.

### 2. Establish the external street network

The editor gives every placed block four [perimeter roads](../src/Model/PerimeterRoad.cs). After sharing edges, that makes **28,348** automatic 768 m segments. The opening uses the default two lanes each way. This artificial lattice could overwhelm any distinction between a connected grid and a cul-de-sac neighbourhood.

- Keep that lattice as the control. In the test network, record boulevard presence, continuity, lane class and any turn restrictions independently of the adjacent blocks. Allow an absent boulevard. Distinguish an assumed road from a confirmed corridor.
- Retain the 358 player-drawn surface sections across gaps. Of these, 172 are diagonal and 250 have a half-block endpoint. Preserve their actual contacts using short explicit links between surface access points. Snapping a diagonal into a staircase can create extra turns. Count an overlapping frontage only once.
- Audit the 19 other groups by resident and job totals. Look at the nearest plausible connection across each important gap. Add verified missing streets, flag intentional isolation and leave unresolved cases visible. Never join areas solely because their corners touch or a highway crosses them.
- Keep all 827 highway sections, 84 junctions and 838 exits in the editor. Filter by infrastructure kind when compiling. Passing no highway plan to the old graph also loses the drawn surface streets. Test that changing only highway geometry or ramps leaves every surface result unchanged.

### 3. Assign the six internal patterns from street evidence

The 17 old drawings were selected for development characteristics. Their labels cannot establish neighbourhood permeability. The local highway and major-road extracts also omit residential streets. Obtain local street centre lines covering the full map, record the source year and treat missing coverage as unknown.

Classify offline. Exclude external corridors from the local counts. For each block, measure public approaches per side, connected pairs of sides, spacing, dead ends and the difference between the two grid axes. Respect barriers and grade separation. Retain the measurements and confidence for inspection. Discard detailed street geometry from the runtime model.

| Layout | Evidence to look for |
|---|---|
| Compact grid | Frequent continuous crossings on both axes |
| Rectangular grid | One dominant axis with fewer cross streets, store its orientation |
| Large grid | Widely spaced continuous crossings on both axes |
| Interrupted grid | Several approaches but only some routes continue through |
| Loops and cul-de-sacs | Branches feed a few collectors, few public crossings |
| Superblock | Entrances serve a site with little or no public passage between them |

Start with reviewed examples of all six, including a hillside and a large industrial site. Keep slope separate. Give unknown sites a visibly flagged fallback for experiments. Let a manual correction survive a new import. Do not prescribe six citywide proportions.

### 4. Compile circulation cells and make their assumptions visible

Keep the 257 × 257 offset grid. Each 768 m cell draws on four adjacent quarters. Each shared face has one identity and two directions. Compile the boulevard and bordering local contributions once. Inside the cell, record allowed entry-to-exit movements, time and relative resistance. Local origins and destinations have their own permissions. A site with two entrances need not permit a public shortcut.

For future aggregation, pass the solver cell extent, boundary contacts, movement costs and local source weights. A whole side can contain several contacts. Keep them separate when a barrier or a future fine neighbour requires it. This lets a larger cell use the same interface later. Build only equal-sized cells now.

### 5. Bring the comparison onto the editor map

Use the existing camera. Store a baseline run and an edited run in memory with the same trip set, legend and selection. Flag a result as stale after an edit. Run explicitly and keep results out of the city save.

| Scale | What the tester should see |
|---|---|
| Region | Street patterns, orientation, evidence gaps, surface groups, reachable demand, incoming flow and signed change as switchable layers |
| Corridor | Both directions at each face, changed streets, alternatives and closure points. Keep zero flow distinct from an absent road or unreachable origin. |
| Selected block or cell | Toggle between the two grids. Highlight the four contributors, their entrances, boulevard and local shares, permitted turns, remaining cost and before/after counts. |

Start with the three comparisons above, then rotate a rectangular grid, close a local shortcut while keeping access, and open a surface connection across a gap. Check trip conservation, unreachable totals and where diverted trips reappear. For a regional test distribute fixed trips among several employment centres using imported jobs as weights, and report unserved demand by group. Keep that demand fixed across street edits. Measure compilation, solving and drawing separately. Add delay and travel-time comparisons only when those quantities exist.
