# Los Angeles 2019 · Placement study

## Resume here

Open the [quadtree preview](out/quadtree.html) to compare original 1×1 placements with adaptive areas from 0.5×0.5 to 4×4. The [build notes](quadtree/README.md) cover the aggregation rules, equal subdivision of dense blocks, proposed local streets, travel estimates and verification. This preview is independent of the census placement scenarios. The [adaptive simulation experiment](benchmark/adaptive.md) applies these rules in City simulation and measures the developing turn.

See the [2019 opening household audit](households/README.md) for the comparison with regional household composition, rents and incomes, and the explanation of the initial dwelling shortfall.

**Los Angeles 2019 is populated in the local game.** The active city and named slot `3ef44815b16b40299bda90a7f9e649d5` received 12,726 blocks across all 17 designs. The initial layout had 819 highway sections and 84 interchanges. The [local access stage](#add-local-highway-exits) added 813 sites. The [surface road stage](#connect-the-mainland-groups) joined every mainland group. The [terminal stage](#connect-every-freeway-end) brought the total to 838 exits, 827 highway sections, 84 interchanges and 358 surface links. Perimeter roads keep their default widths. The five island blocks remain separate. The saved city remains at the opening. See the [turn benchmark](benchmark/README.md) for the full-map memory work and comparison with a separate district. The user wants an approximate 2010s city. Special facilities and simulation tuning are outside this study.

The local, Git-ignored highway-only backup is `data/maps/3ef44815b16b40299bda90a7f9e649d5/highways-only-2019.bak`. The game and importer share the same [block templates](../../data/templates/) and [zone definitions](../../data/zones/). Any game session opened before the import needs to reopen the project to see them.

### Density and construction

Each placement stores separate housing and employment fractions of the shared template in `stock.density`. Omitted density means the full design. A zero multiplier excludes that use. If the design has no such use the importer leaves its multiplier at one. Editing a shared design keeps these local multipliers. New player placements use the full design.

At opening, built capacity equals the local cap on all 12,726 placements. This removes about 3.80 million unbuilt homes and 4.85 million unbuilt job spaces previously implied by the template choices. Vacancy, household sharing, subdivision, removal and subsequent rebuilding within the cap remain separate. The density fractions are fitted to observed stocks and do not estimate real-world legal zoning.

The ordinary map shows built capacity from the bottom in solid colour, remaining allowable construction above that in faded colour, and the excluded part at the top as transparent terrain. Mixed designs average the two uses equally after multiplying each by its own density. These bands do not describe the physical location of buildings. The construction report measures completion against local limits.

The original populated opening is backed up as `data/maps/3ef44815b16b40299bda90a7f9e649d5/before-density-2019.bak`. To reproduce the migration with the original IDs, append `-- --migrate-opening data/maps/3ef44815b16b40299bda90a7f9e649d5/before-density-2019.bak` to the command below. This checks the original checksum and writes only the staging directory. The migrated opening SHA-256 is `f2b7c37a843623e72a93afb3ebabe07a27aef85a57b401b5b68c6c810adac97f`.

### Reproduce the placement stage

After rebuilding the baseline and tile CSV below, run `dotnet run -c Release --project tools/la-preview/populate/Populate.csproj` from the root with all 17 LA templates, roads and zones available under `data/`. This rebuilds only `tools/la-preview/out/populate/`. It requires the original highway checksum, checks the complete tile grid, reloads the staged city through ProjectStore and checks all placements and traffic parcels. Placement IDs are newly generated on each run. Never replace a subsequently edited save with this opening snapshot.

The importer caps local homes and jobs at the exact template limits, scales residents by the share of local homes accommodated and assigns built workplaces in the design's sector proportions with all built positions active. The initial import totals **16,653,561 residents, 5,777,389 homes and 6,260,740 active positions** rounded to whole units. Differences from the atlas below reflect fractional design capacities. Perimeter roads keep their game defaults.

- To reproduce the network without any save or downloads, follow [Rebuild the highway baseline](#rebuild-the-highway-baseline).
- For a fresh atlas, rebuild the highways first, then [build the placement preview](#build-the-placement-preview). If the local cache already contains `.godot/la-inputs/tiles.npz`, start at `classify.py`.
- To inspect a placement, look up its zero-based column and row in [tiles.csv](out/tiles.csv). Use `design`, `homes_fit`, `residents_fit` and `jobs_fit` for the latest proposal. A tile starts at game coordinates `(256*x, 256*y)`. Class 0 leaves it empty. The fit is an estimate based on rounded capacities. Before importing, cross-check the actual block and zone library against the capacity arrays in [classify.py](classify.py).
- The commands below write to local caches and `out/`. They never publish to the game. The active city and per-map saves, generated previews and download caches are excluded from Git. A new checkout needs the source scripts, their inputs and the project model code. Preserve player changes and use the game's manual save workflow for any future publication.

Open [the offline map](out/explore.html) or the [full grid](out/los-angeles-2019.png). Compare the first pass, the revised 14-design pass and the 17-design proposal. The Jobs gained layer compares the current choice with the first pass at the same cutoff. The map has seven layers and nine cutoffs. Select a tile for its local estimates, design capacity and deficits. The transparent PNG has 6 × 6 pixels per game tile. Its top left is game tile (0, 0). The game grid rotates north toward the upper right.

## Add local highway exits

Run from the root after the placement stage. Use the populated opening **without exits**. To reproduce the exact local save, use `data/maps/3ef44815b16b40299bda90a7f9e649d5/before-exits-2019.bak` as the input in both commands. This is the density-capped opening with the original placement IDs. The staged placement file shown below also works with fresh IDs.

```powershell
python tools/la-preview/highways/exits.py tools/la-preview/out/populate/city.json
dotnet run -c Release --project tools/la-preview/exits/Exits.csproj -- tools/la-preview/out/populate/city.json
```

[exits.py](highways/exits.py) uses the frozen [ramp extract](highways/ramps.json.gz), the same route plan as the baseline and the borders of the populated tiles. The optional [ramps.py](highways/ramps.py) rebuilds the extract under `out/highways/` from the original 6 December 2026 Overpass snapshot in `tools/age-pyramid/data/metro/highways-raw.json`. Compare the uncompressed rows before updating the bundled input. Ramp data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright), supplied under the [ODbL](https://opendatacommons.org/licenses/odbl/1-0/). The layout is a proxy for the 2010s. Exact historical geometry and ramp counts have not been independently verified.

1. Trace motorway links in travel direction for exits and backwards for entrances, up to 3.5 km. Stop at local roads, opposing turn pockets or an inferred street end. Do not follow a branch into another freeway. Include direct freeway ends at surface roads. A diverging throat with several destinations counts once. Smaller streets are missing from the source and some ramps can be misclassified.
2. Match numbered corridors, project the street ends onto the drawn highway and group ends within 500 m along it. Prefer groups with more observed movements. Snap each group centre to the nearest available transverse border on its corridor. Keep the 800 m network spacing rule and limit each group to 2 km straight-line displacement and 2.5 km along the road. Allow one nearby site to move to resolve a conflict. Individual street ends can be farther from the site than the group centre.
3. Estimate entrance and exit capacity separately. Start with the narrowest approach, at 1,800 vehicles/hour per lane, capped at two lanes. A missing segment width counts as one lane and entirely untagged paths get 900. Divide shared feeder widths across competing movements and round down to a supported tier with a 900 minimum. This reduces 89 trace rates. The minimum may still overstate very small shares. Use the strongest throat for each direction without summing parallel branches.
4. Use separate ramp pairs where all four movements were identified and the highway continues. Otherwise use the game's shared pair, combining directional rates separately for entry and exit, rounding down to a supported tier. This permits unobserved directions at partial interchanges. At 29 sites only entrance or only exit evidence was found and the missing movement gets the minimum 900. These are service assumptions, not observed traffic volumes.
5. [Exits.csproj](exits/Program.cs) checks the legal crossings with HighwayPlan, reloads the staged save, verifies that removing the exits restores the input exactly, then checks every ramp against adjacent road links and verifies mutual reachability. Only use `out/exits/city.json` after a successful run. The scripts do not publish to the game. Preserve subsequent edits and turn history.

The local reference output SHA-256 is `a9332b03aac50236e5f5186ea728fc1bcf8faeccf51a49067c2a76be0cd73846`. The [site list](out/highways/exits.csv) uses game cells and the game's positive axis. Zero in the reverse columns means shared ramps. The [trace audit](out/highways/ramp-audit.csv) lists the OSM way at the freeway, offset in metres, source type and rate adjustments. The [unmatched rows](out/highways/unmatched.csv) use half-block coordinates.

- 3,571 of 3,713 traces were represented. 64 had no modelled route, seven were outside the drawn section, and 71 lacked a nearby suitable crossing. Median street-end offset was 311 m, the 95th percentile was 899 m and the largest was 2,905 m.
- 813 sites include 614 directional and 199 shared pairs. Of 2,854 directed ramp links, 297 have 900 vehicles/hour, 2,220 have 1,800 and 337 have 3,600. All 498 freeway turn links remain.
- The round-trip component containing all exits reaches 12,214 of 12,726 blocks. The other 512 contain about 185,715 residents and 38,813 active positions. This checks topology only. Travel times, congestion and actual hiring outcomes remain unmeasured.

## Connect the mainland groups

The [route plan](streets/roads.csv) is the reproducible input for the surface road stage. One row is a player-drawable stroke. Coordinates are half-block vertices from 0 to 512 and lanes apply in each direction. Start with the unedited opening after the exit stage, using the local backup below or the previous stage's `tools/la-preview/out/exits/city.json`.

```powershell
$opening = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/before-surface-roads-2019.bak'
dotnet run -c Release --project tools/la-preview/streets/Streets.csproj -- $opening
```

[Program.cs](streets/Program.cs) checks the source, applies the strokes through the infrastructure network, reloads the staged file and validates ramp counts, street widths, duplicate links and two-way access from a reference ramp. It also checks that removing the added infrastructure restores the original serialized city. Only use `tools/la-preview/out/streets/city.json` after a successful run. This command never publishes a save. The SHA-256 for the local opening with original placement IDs and these roads is `2ae56a628d6cb2f7b3466c90b72a61cab760d80a59dea540893150006db7d177`.

### Optional route regeneration

```powershell
python tools/la-preview/streets/route.py $opening
Compare-Object (Get-Content tools/la-preview/streets/roads.csv) (Get-Content tools/la-preview/out/streets/roads.csv) -SyncWindow 0
```

[route.py](streets/route.py) needs the project terrain, original OSM extract from the exit stage, NumPy, Pillow and the cached SCAG land-use tiles and legend from the placement preview. It writes the proposed strokes and a [group audit](out/streets/groups.csv) under `out/streets/`. Review changes before replacing the bundled plan. The group coordinates identify one member of a connected area. The roads listed are nearby guides, and individual links can also serve neighbouring groups.

The algorithm joins touching block perimeters and seeds the main component with the already verified exits. It grows paths to detached frontages on the half-block grid. Once a path connects a group, both that path and the group's existing streets can serve later connections. Costs favour shorter, straighter approaches near primary or trunk streets in the December 2026 snapshot of © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) under the [ODbL](https://opendatacommons.org/licenses/odbl/1-0/). The search avoids sea-level or lower vertices, screens inland water with SCAG samples and excludes steps over 12% grade on the sampled terrain. This is a simplified layout. Some links are inferred across gaps in the source coverage. Grade, land use and bridge feasibility within each grid interval remain approximate.

Each connection uses the lower median of local lane estimates along its path. A step without a closely aligned road defaults to one lane each way. 91 connections have one lane per direction and 18 have two. No highway exit, block, population, employment, density cap or street width override was changed.

The 342 strokes form 344 sections totalling 455.904 km. The round-trip component grew from 12,214 to 12,721 of 12,726 blocks, adding 109 groups and 507 blocks with about 182,886 residents and 37,337 positions. Only five Catalina Island blocks remain separate. No mainland road was invented over the ocean. This tests connectivity, leaving travel times, congestion and employment outcomes for a live developing turn.

## Connect every freeway end

The [terminal script](terminals/Program.cs) expects the output from the surface road stage. From the repository root use the original local backup or substitute `tools/la-preview/out/streets/city.json` after rebuilding that stage.

```powershell
$opening = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/before-terminal-exits-2019.bak'
dotnet run -c Release --project tools/la-preview/terminals/Terminals.csproj -- $opening
```

All 31 highway ends need explicit entry and exit ramps. Six already had them. Preserve the 813 previous sites and add 25 shared pairs. Extend 12 stubs by one half-grid step to make a transverse meeting or respect the 800 m spacing rule. Add 14 surface strokes over open land, including a common northern feeder. These are schematic links to the populated grid, including at the map edge. They do not model traffic outside the map. Use the supported two-lane rate of 3,600 vehicles per hour per direction at 16 new boulevard sites and 1,800 at nine street connections. These are design assumptions with no measured counts.

The tool stages `out/terminals/city.json` only. It reloads the file, checks ramp capacities and interchange counts, and requires a two-way street-only path between each ramp and a block gate, plus mainland connectivity. The five island blocks stay separate. The published opening SHA256 is `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`. The [adaptive benchmark](benchmark/adaptive.md) predates the new ramps. Use the backup above to reproduce it. Regenerate the [quadtree map](quadtree/README.md) after changing the named save.

## Results

Among the nine cutoffs, **200 residents or 100 primary jobs** gives the fewest occupied tiles while retaining at least 98% of each geographic total. It selects 12,726 of 65,536 tiles. This is a placement study with no city writes and no turn calculations.

| Measure | Entire grid | On selected tiles | Within chosen designs | Fit / grid |
|---|---:|---:|---:|---:|
| Residents | 17,462,297 | 17,137,191 | 16,653,420 | 95.4% |
| Dwellings | 6,099,672 | 5,966,316 | 5,777,331 | 94.7% |
| Primary jobs | 7,087,423 | 7,008,784 | 6,260,767 | 88.3% |

Each design can be built and occupied in part. These estimates cap housing and employment separately at full design capacity. Residents scale with the share of observed dwellings that fits, a conservative proxy that excludes people on tiles with no measured homes. The game itself can allow crowding. Job counts refer to primary workplaces, with no vacancy allowance. No employment allocation has been simulated. Positions may change sector. Only 3,531,033 of the fitted positions overlap the four broad target sectors locally, using proportional template job shares. The sector crosswalk is approximate, particularly for services.

## Comparing passes

The same 12,726 tiles are selected throughout. A replacement must preserve the fitted number of homes, jobs and local sector overlap on **each** tile. No residents or workplaces are moved between tiles. Counts are rounded independently.

| Pass | Estimated residents accommodated | Primary jobs accommodated | Local sector overlap | Large gaps |
|---|---:|---:|---:|---:|
| Original 14 | 16,475,407 | 5,536,247 | 2,944,782 | 2,408 |
| Revised 14 | 16,527,493 | 5,758,647 | 3,049,523 | 1,932 |
| Revised 17 | 16,653,420 | 6,260,767 | 3,531,033 | 1,058 |

The revised rules recover about 222,401 jobs. The three prototypes together add a further 502,120 jobs. The best two-design combination for jobs is Main Street plus Boulevard Center. Including Workshop District adds 106,044 jobs to that pair and improves local sector overlap by 140,343 positions. See [all combinations](out/comparison.csv).

[Prototype layouts](out/mixed-blocks.png) show the three additional designs. LA 15–17 live in the shared game library. The importer refreshes its working copies in the ignored output directory on each run. They use the existing LA roads and zones plus Storefront Offices, Workshops and Community Services. Each prototype was tested in the game model with both fully built and empty-zoned placements. No special facility mechanics are assumed.

| Prototype | Full homes | Full jobs | Selected tiles |
|---|---:|---:|---:|
| LA 15 Main Street | 1,271 | 999 | 1,046 |
| LA 16 Workshop District | 794 | 3,754 | 168 |
| LA 17 Boulevard Center | 4,395 | 5,114 | 83 |

**Limitations.** The cutoff excludes 78,639 jobs. The chosen designs leave another 748,017 jobs without space. Only 56.4% of fitted positions match the local sector estimates. The proposed mix still overrepresents offices and retail and underrepresents services and industry. Full zoning grows from 9.12 million to 11.11 million job slots. An eventual city import should use the fitted stocks rather than filling every design to capacity. No gameplay outcomes or future development were tested.

- [Design totals](out/designs.csv) include empty land as row 0. [Cutoff trials](out/thresholds.csv) hold the design ranking fixed. The zero cutoff includes any positive population or jobs, including tiny polygon slivers.
- [Tile inventory](out/tiles.csv) uses zero-based coordinates and geographic centres. A large gap exceeds 20% of target **and** 50 homes or 100 jobs. The selected design has a large gap on 1,058 tiles. All 17 designs are short by this test on 28 tiles.
- A separate size test screens out designs offering more than three times the local target and more than 450 homes or 350 jobs in the respective use. On 1,839 tiles, every option is too large or falls short. This figure includes the 28 above. This same upper limit applies to replacement candidates. An unchanged original tile can still be oversized.
- [Area comparisons](out/areas.csv) use tile centres within 5 km of named reference points. These circles overlap, especially around Downtown and Koreatown. Do not sum them or interpret them as municipal totals. Losses include both the cutoff and design limits.

## Inputs and method

1. [Census 2020 tabulation blocks](https://www2.census.gov/geo/tiger/TIGER2024/TABBLOCK20/) supply POP20 and HOUSING20 as near-year proxies. The [2019 California LODES 8 WAC](https://lehd.ces.census.gov/data/lodes/LODES8/ca/wac/) file uses S000 JT01, counting primary jobs once by workplace. The region is the exact 196.608 km square from the game, including parts of adjacent metros. It has no official statistical boundary.
2. Intersect the polygons with the rotated grid from tools/age-pyramid/src/metroGrid.json. Only in-grid area contributes. For split polygons, apportion within that share by residential or workplace samples from the [Southern California Association of Governments 2019 Annual Land Use](https://hub.scag.ca.gov/datasets/ea9fda878c1947d2afac5142fd5cb658_0/about) map service. Sample spacing is 1/3000 degree, roughly 31 × 37 m. Only recognised colours at least half opaque count. Two additional sample weights distributed by area reduce sensitivity to tiny parcels. Where the raster lacks relevant samples, area alone determines shares. Of selected tiles, 162 had no recognised developed sample. The method conserves in-grid totals before the cutoff. It cannot resolve the exact locations of buildings or workers within a polygon.
3. Group LODES sectors into rough building uses as documented in overlay.py. For the baseline compare the 14 existing templates using rounded game capacities and weights of 35% housing, 30% jobs, 20% sector mix and 15% physical form. Form uses multifamily land share, employment land class and local terrain gradient. The script penalizes shortages and implausible oversizing. An initial run scattered Downtown across 163 tiles. Requiring at least one third of design job capacity for Office Hub and Downtown, plus use and terrain checks, reduces Downtown to 10 tiles. A single weak four-neighbour tie break uses a fixed 100/50 reference mask. These are first-pass design assumptions.
4. For the second pass, scan the original designs for improvements, then compare candidates 15–17 against the revised 14-design result. Hold the original near-tie decisions unless an eligible replacement scores more than 35 points. Score each added home as two points, each job as one and each sector match as one. Deduct 0.12 per additional unused home and 0.07 per additional unused job slot. Reject heavily oversized replacements, keep tower designs away from industrial corridors and restrict new high-density residential choices to tiles with multifamily evidence or at least 1,250 homes. See classify.py for all rules. Comparisons are in-sample, with heuristic weights and rounded capacities.
5. The illustrated highways come from the verified baseline. They are a visual reference only. Review road connectivity and job gaps before importing any placements.

## Rebuild the highway baseline

Run from the repository root using Python 3.11+ with its standard library and the .NET 8 SDK. The check project compiles the game's model and persistence code directly. No Godot window, live save, old `.godot/la2019` files or web service is needed.

```powershell
python tools/la-preview/highways/create.py
dotnet run --project tools/la-preview/highways/Check.csproj
Get-FileHash tools/la-preview/out/highways/verified.json -Algorithm SHA256
```

The first command writes `candidate.json` and `sections.json` under `tools/la-preview/out/highways/`. Each section records the corridor name, start and end in half-block coordinates, and lanes per direction. The second command validates the candidate and writes the canonical `verified.json` only after successful checks. Check both exit codes before using any existing output. The reference hash appears below. An optional path after `--` checks a highway-only city without writing a verified file.

Expected results for the supplied layout are 768 nodes, 819 sections, 84 interchanges, 498 directed connector turns and about 1,837.62 km of highway centreline. The loader checks player-drawable strokes, half-block snapping, legal connector arms and a stable serialization round trip. The compiled network has 2,388 directed links, 31 starts and 31 ends. All 930 distinct ordered terminal pairs are reachable. These are geometry and connectivity checks only.

### How the highway scripts fit together

1. [geo.py](highways/geo.py) projects the bundled [motorway extract](highways/motorways.json.gz) onto the same rotated [grid](../age-pyramid/src/metroGrid.json) as the atlas, groups numbered routes and chains adjoining ways. The frozen input contains 13,137 motorway ways from the project's Overpass snapshot of 6 December 2026 UTC. It provides geometry for an approximate 2019 scenario. It is not a historical survey. Motorway data © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright), supplied under the [ODbL](https://opendatacommons.org/licenses/odbl/1-0/).
2. [axes.py](highways/axes.py) chooses a guide for each main corridor from length-ranked chains. It handles branches, trims and the northern US 101 extension. Index choices depend on the frozen extract. Running the script separately prints candidate crossings and median lane hints. A question mark flags a separation above 0.75 half-blocks. The hints do not determine connectivity.
3. [layout.txt](highways/layout.txt) is the human-edited route plan. Each line starts with a corridor name, then ordered `x,y/lanes:headings` anchors. Coordinates range from 0 to 512. One step is 128 game cells or 384 m. Lanes apply in each direction until the next anchor. The final anchor omits the lane count. Headings are optional, numbered clockwise from 0 at screen right to 7 at upper right. A single digit fixes both arrival and departure. Two digits specify arrival then departure, with `-` unconstrained. For example, `203,263/5:67` arrives going up and leaves going upper right with five lanes per direction.
4. [design.py](highways/design.py) finds half-block paths between anchors, penalizing deviation from the guide and sharp turns. Short connections without guides use straight interpolation. [create.py](highways/create.py) checks for loops, duplicate steps, unexpected junctions and below-water points, then merges straight runs of constant width. [turns.py](highways/turns.py) controls non-straight movements. A pair of arm numbers enables both directions. The restricted table limits allowed pairs, boost and heavy request two and three lanes respectively, capped by both arms.
5. [create.py](highways/create.py) restores the original [traffic settings](highways/traffic.json) and expands [half-block terrain](../../data/terrain/elevation-half.bin) to the game's altitude format. [Program.cs](highways/Program.cs) checks the result. If intentionally changing the layout, review the expected counts and connectivity before changing any reference values.

For source inspection, run `python tools/la-preview/highways/geo.py` to export projected chains, or pass it the original local `tools/age-pyramid/data/metro/highways-raw.json` to regenerate the compact extract in `out/highways/` and compare the uncompressed data. Each row keeps the route reference, lane tag, first and last node IDs, and ordered latitude/longitude pairs. The original raw download is optional. The extractor never replaces the bundled snapshot. Running `design.py` prints the planned junction arms.

## Build the placement preview

Run the following commands from the repository root. The first two commands use the public data cache. The atlas reads `out/highways/verified.json` first. For compatibility with the earlier workspace it falls back to `data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json` only when the verified file is absent. The map layer uses the highway geometry and ignores any city placements. Open [atlas.html](atlas.html) or the standalone [out/explore.html](out/explore.html) after building. `atlas.html.in` is the generator template.

Use Python with NumPy, pandas, Pillow, Shapely 2.2, pyogrio, packaging and certifi. The static renderer uses Windows Segoe UI. Public downloads and intermediate arrays stay under .godot/la-inputs. Only run the sample step with a locally generated pieces.npz.

```powershell
python tools/la-preview/fetch.py
python tools/la-preview/overlay.py
python tools/la-preview/classify.py
python tools/la-preview/atlas.py
node tools/la-preview/verify.cjs
```

The Node check verifies the embedded data and control logic with a stub canvas. Both HTML entry points were also visually checked in headless Chrome. The PNG is rendered separately. Source snapshots have these SHA-256 digests.

| Input | SHA-256 |
|---|---|
| Bundled motorways.json.gz | 1ee0b60baa03af27573795b14088777d65b39430f198305896f79a2d06ba5055 |
| California blocks archive | 67b0e53891e714d3276897e34bb060174b9289a3c184e7290ed97ba0f367bd34 |
| California primary jobs archive | e78da71c997f44164f555912e8975aa1d7a02cd3baf36bfea22ea287e2f39923 |
| SCAG land PNGs concatenated by filename | fa91501a09269da62355f87638b0b0b081e0c251de374ba8f8eebfd89b482b9d |
| Highway-only Los Angeles 2019 verified.json | 97cf3544e6d31382739451846e8f976e74c645ef4f6123b4cd72a1a2649cf845 |
