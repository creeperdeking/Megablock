# Los Angeles 2019 · Quadtree preview

[Interactive map](../out/quadtree.html) · [Overview](../out/quadtree.png) · [4×4 maximum group table](../out/quadtree.csv)

The preview reads the named LA save. Its adaptive views include 384 m simulation cells inside dense blocks. The player still edits the original 768 m parent. Select **Inspect a subdivided block** to zoom to the busiest parent and click any quarter. This offline map never changes a save. The game also offers an [adaptive simulation preview](../benchmark/adaptive.md) that rebuilds this partition directly from the open city.

## Rebuild

Run from the repository root with .NET 8, Python 3.11+, NumPy and Pillow (Windows Segoe UI fonts), and Node for the offline UI check. The terrain and place labels use the original atlas's grid. The raw census cache is unnecessary. The generated files stay in the ignored `tools/la-preview/out` directory.

```powershell
dotnet run -c Release --project tools/la-preview/quadtree/Routes.csproj
python -X utf8 tools/la-preview/quadtree/preview.py
python tools/la-preview/quadtree/test_preview.py
node tools/la-preview/quadtree/verify.cjs
```

[Program.cs](Program.cs) loads a temporary copy of the slot and the local templates, zones and roads. It uses the game's traffic parcels, highway plan, perimeter overrides and directed road graph. Rebuild routes after changing any game input or routing code. The Python step checks the city hash and the subdivision threshold. Keep the route exporter’s splitAbove and the preview’s HIGH in sync. Run just the Python step after a presentation change. The map is a self-contained HTML file. The Node smoke test runs the page script against a stub canvas for the 2019 opening.

## What is grouped?

Start at the map origin, using non-overlapping aligned squares of the selected maximum size. Test a square against the original placements before descending. Merge at least two placed blocks if the unrounded sum of all residents and active jobs is strictly below 10,200. There is no lower activity threshold. Every distinct pair of original blocks must have a valid free-flow trip of at most 600 seconds in each direction, including access time. A missing route or a single longer trip disqualifies the square. Each constituent must have at most 3,200 residents and at most 3,200 jobs separately. On failure test each quarter independently. At 1×1 apply the subdivision test below. Empty tiles have no population, jobs, road gates or group membership. A partial square can span gaps. Ties in footprint favour the larger square.

The group keeps original placement IDs, design names, stocks and separate office, commercial, industrial, service and other job totals. The CSV lists the top-left grid coordinate, size in tiles, residents (`r`), zoned homes (`homes`), active positions (`j`), job sectors, time diagnostics in seconds, number of ordered pairs lacking a round trip, placed block count and stock IDs. Every resolution checks exact coverage and totals to an absolute tolerance of 1e-7.

## Dense blocks

The adaptive views split a single original block only when its residents plus active jobs exceed 10,200. Equality leaves a single 1×1 area. A block over that threshold cannot be merged because it already exceeds the combined limit. The original 1×1 view always retains whole blocks.

Each 0.5×0.5 quarter receives exactly one fourth of its parent’s residents, zoned homes and jobs in every sector, without rounding the stocks. Each shares the parent design and stock ID. In the CSV use the stock ID together with the quarter column (1 top left, 2 top right, 3 bottom left, 4 bottom right in map coordinates). Coordinates are in 768 m units and can end in .5. The original block count includes a subdivided parent once. The merged-area mean continues to cover only groups of multiple original blocks.

Each subdivided parent gets two proposed local streets connecting the midpoints of opposite sides through the centre. The preview uses the existing graph builder with one lane per direction on those streets, the original outer street widths, and the original highway plan and exits. New quarter gates are at their side midpoints. The adaptive graph is built before testing nearby merges. The saved template and player-visible roads are unchanged. The additional streets are a modelling assumption for dense areas.

## Internal travel

The route export retains all ordered pairs of unsplit blocks inside each original 4×4 square, plus a separate 4×4 matrix of trips between siblings for every split parent. A shortest path can leave the square. Paths use both access connections, legal directions and open road links. Within one original block the saved 120 seconds apply. Adjacent parcels can share an access point with two 45-second connections, so their free-flow time can be shorter. A quarter has half the travel distance by assumption, so each gate connector costs 22.5 seconds and a within-quarter trip costs 60 seconds. Trips between siblings use the directed street graph. No parking, congestion, shopping feedback or actual trip assignment is calculated in this spatial study.

For the general one-way time, weight each ordered pair including same-block pairs by the product of activity (residents plus jobs) at each end. For the work diagnostic, weight by residents at the home and active jobs at the destination, using the reverse path for the return. Report no work estimate if the group lacks either use. A missing direction suppresses group estimates. `longest` considers all member pairs, including those without jobs. The ten-minute merge test uses unrounded individual times, independent of the weights. Keep actual member costs for eligibility decisions. A group mean cannot establish that every job is reachable.

## Opening checks

City SHA256 `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`. The adaptive graph has 47,962 nodes and 122,490 directed links after the [terminal connections](../README.md#connect-every-freeway-end). The 838 exit markers include every one of the 31 freeway ends. All member pairs have return routes. The 59 dense parents get 118 local streets.

| Maximum | 0.5×0.5 cells | Single blocks | 2×2 groups | 4×4 groups | Areas |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1×1 | 0 | 12,726 | 0 | 0 | 12,726 |
| 2×2 | 236 | 3,540 | 2,619 | 0 | 6,395 |
| 4×4 | 236 | 3,226 | 1,730 | 446 | 5,638 |

With 4×4 enabled, 332 of the 2×2 groups and 440 of the 4×4 groups are partial. The travel rule split 30 otherwise eligible 4×4 squares. The longest remaining one-way trip is 587.664 seconds.

Population averages count each resulting area once, including areas with no residents. Divide total residents in the selected areas by their count before rounding. The 2,176 merged areas average 3,999 residents (4,130 for 2×2 and 3,491 for 4×4). The 236 quarters average 987 residents. Including the quarters and 3,226 single blocks brings the overall average to 2,954 residents per area.

For the 2019 opening with 4×4 enabled, 10,200 is the nearest threshold in steps of 100 to the target of 4,000 residents per merged area. The earlier threshold of 8,192 gave 3,270. The threshold is fixed across resolutions and does not guarantee this mean for a different city.

The area-pair statistic is the reduction in the square of the area count. Road work and the cost of retaining within-group detail still need separate benchmarks.
