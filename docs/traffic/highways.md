# Highways in planning turns

## Surface roads between blocks

In **Map → Streets**, select **Draw road**. Choose one, two or three lanes each way. Click the starting point and each bend, then double-click the last point to finish. Right-click while tracing to back up one point. Shift-click a finished section to apply the selected width. Select inspects a section. The ordinary Delete, undo, redo and manual save controls apply.

Roads snap to the half-block grid. Horizontal, vertical and 45° segments use their geometric length, the city street speed and 1,800 vehicles/hour per lane before signals. The pale outlines show the physical frontages, including the transparent parts of density-capped blocks. End a road at a frontage or corner to connect. Streets meeting each other form at-grade junctions, with signals on three or more approaches. Highway crossings stay separate until the player adds a ramp with **Exit**.

Existing frontages use **Block edges**. A trace cannot cut through a block or overlap another road on the same layer. If a later block adds a frontage beside a drawn road, its perimeter controls that shared interval. Removing the block exposes the original street again. Blocks cannot be placed across the interior of a road.

GP-156 checks that linking isolated homes and jobs allows hiring in a live developing turn, plus diagonal lengths, ramp access, lane choices, invalidation, save/reload and undo. Surface roads use the existing urban traffic model. There is no separate rural speed or grade penalty.

## Building and editing

1. Choose **Lanes** in Map. Set 2–7 lanes along the direction you are about to draw and 2–7 in the return direction. The default is three each way. Each subsequent section uses the current selection. You can change it at a waypoint while drawing. Double-click to finish.
2. With **Highway** active and no trace in progress, **Shift-click** an existing section to change its lanes. Arrows refer to the screen. Straight sections with matching directional capacities merge. **Select** shows the lane counts and service rates of a built section.
3. Choose **Exit**. Click a white dot to build at a boulevard or surface-road crossing, or a green ring to change or remove an exit. Set entrance and exit independently. By default the two highway directions share the ramps. Enable **Separate ramps by travel direction** for a pair per direction. Grey crossings are too close to another exit.
4. With **Highway** active, click a meeting of three or more highway arms. **Separate** leaves only straight continuations. A 1, 2 or 3 lane preset sets all turns. Click individual cells to change or disable a connector. For instance, row ← and column ↓ let drivers arriving from the left leave at the bottom. The reverse requires row ↓ and column ←. Apply the interchange to save.

## Service assumptions

| Facility | Estimated vehicles/hour | Estimated free flow |
| --- | ---: | --- |
| Highway section, per direction | 3,600–12,600 | 110 km/h |
| Minor ramp | 900 | 250 m at 50 km/h |
| Standard ramp | 1,800 | 250 m at 50 km/h |
| Major ramp | 3,600 | 250 m at 50 km/h |
| Freeway turn | Off, 1,800, 3,600 or 5,400 | 250 m at 50 km/h |

Mainlines and connectors use 1,800 vehicles/hour per lane. Minor ramps meter a single lane at half rate. Standard ramps have one lane and major ramps have two. Storage follows physical lane count. Each ramp or connector adds 18 seconds on the link itself. A freeway turn replaces up to 125 m on each approach, limited to a quarter of that adjacent section. Through movements retain the original total distance and time, with the smaller of the incoming and outgoing lane counts across the junction. Directed connectors share the capacity of their receiving mainline.

## Network rules

- A transverse intersection may be on a shared edge, a corner or the end of the highway. Running along a boulevard creates no ramp along that overlap. The tool uses drawn surface roads and the oriented outlines of placed blocks, including empty zoning. It ignores interior streets.
- The minimum is 800 m along the shortest connected highway path, including bends. A crossing of separate highways contributes no path between levels. The editor keeps the two arms of a bend connected. For spacing, the arms of a connected interchange share a site even when only some turns are open. A straight 768 m block falls short of the 800 m minimum. Its diagonal spans about 1,086 m. At a separated crossing with multiple possible exits, the handles sit along their respective highways.
- At a configured interchange, a boulevard exit serves its own highway axis. A turn is a distinct directed link from an inbound approach to an outbound one. Drivers cannot chain two connectors inside the same junction to bypass a prohibited turn.
- Older maps retain three lanes per direction, shared standard ramps and their original unrestricted connected nodes. An old connected node acquires connector limits when the player applies the interchange menu. Configure that junction before splitting the ramps of a coincident exit by direction.
- The estimator treats a ramp as a positive-length link between distinct nodes at the same map point. Mainlines and ramps have no signal phases. At an existing signal, an approaching boulevard driver entering a ramp uses the through/right group. The shared downstream link limits service. Directional queue storage uses the lane count of the link. Road pressure shows separate selectable dots for the on-ramp and off-ramp.
- Preview and Next turn freeze the highway geometry alongside the placements. Employment, shopping and housing use the resulting costs, with the existing daily work budget, parking and economic rules. Changing the network invalidates the preview and incompatible saved expectations. An older map with no exits retains boulevard-only access. The historical report keeps the graph used to compute it.

Eligible crossings are only geometry for the tool and spacing search. The traffic graph splits a mainline at installed ramps and highway nodes. Removing the underlying road or the last block supplying the boulevard removes orphaned exits. Undo restores the previous geometry. A new highway connection that would make existing exits too close is rejected. On load, invalid entries are discarded in build order with a warning.

## Validation

GP-150 checks that a one-way freeway turn cannot support a round-trip hire. Opening the return makes hiring possible without changing the through travel time. It also checks asymmetric capacity and storage, bends, saving, editing, and turn history under the developing fractional spillback method with adaptive routes and shopping feedback. These are game assumptions. Real-world LA capacity validation remains open.

GP-092 exercises disconnected employment, a faster bypass on a connected corridor, an overloaded entrance, legal turns at highway crossings, spacing, preview invalidation, editing, save and rewind. The fixed-demand ramp pulse offers 500 workers in one ten-minute bin against 300 vehicles of service and 35 vehicles of estimated ramp storage. The test checks held demand, discharge, balance and storage. The developing cases separately check employment and routing with fractional hiring and adaptive spillback.

GP-093 is an opt-in free-flow benchmark. Run with `MEGABLOCK_BENCH=1` and filter the Release test project to `HighwayTests.Metro`. The output is `highway.json` in the traffic results folder. The fixture has 2,000 blocks, four highways, 100 interchanges, and a single origin at the west end of the first row. The destination is at the east end. Both variants use 45-second parcel connectors and no parking or time bins.

One local run of the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, single-threaded, one repeat per case, baseline first. The timer includes plan capture, graph construction and the single-origin free-flow search. It excludes fixture setup, hashing, assignment and development. Allocation is on the calling thread only.

| Case | Links | Highway preparation | Graph including preparation | Total | Bytes allocated | One-way cost |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Boulevards | 16,360 | — | 1,435 ms | 1,457 ms | 8,206,304 | 2,799.5 s |
| With highways | 16,768 | 82 ms | 1,321 ms | 1,349 ms | 10,005,600 | 1,332.5 s |

The baseline input SHA-256 was `096162145F445E7E2DFCEFB9F5B5D017AB58101C2445F1DDBD0C2A3BD4475D17`. With highways it was `2C6D5CD69A74BACA2BE160F00F7D31597B3E390A9B52EC0740EC58282116DC2B`. Single-run timings include warm-up effects. No conclusions about relative solver speed or full-turn runtime follow from this measurement.

The model estimates access and pressure. It does not simulate physical merges, weaving, lane priorities, detailed ramps or intersections inside a block. GP-022 through GP-024 remain open for physical validation. Independent empirical accuracy remains NOT_MEASURED (GP-027).
