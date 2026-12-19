# Can farms start a town?

**Card 6 experiment · 18 December 2026 · Historical LA, 1860–2020**

The Oxnard plain developed a small settlement from local farm work. Nearby places also grew when we withheld that work from Oxnard. The stronger result is that the **same rule can start several settlements independently**. None of the runs reproduced the scale of modern Oxnard.

## What we tested

Could a place with no residents attract its first households if the land supplied work? If Oxnard then helped other towns start, removing its farmland alone should reduce development in the surrounding area. A separate test withdrew farm demand after the town formed, to see whether other activities could sustain it.

- Count a 768 m square once if its centre is above sea level, relief across the corners and centre is at most 20 m, and a mapped river is within 5 km. Assign it to its zone or the nearest simulated block within 5 km. This yields 3,266 km² across LA, including 176 km² around Oxnard.
- Allow 20 jobs per km² of remaining land, independent of existing residents. Estimate the built fraction from homes at 15 per hectare and jobs at 80 per hectare, divided by net developable hectares. Require a road path to downtown LA, including before cars. The `local` control drops that requirement.
- Reserve up to 10% (`limited`) or 50% (`fields`) of each turn’s industrial job target. Allocate the balance as usual. Firms close 24% of the gap every two years. No town receives extra starting homes. Construction, migration and regional employment can still change in response.

These are trial assumptions. The river test ignores soil, irrigation, groundwater and seasonal flow. The simulation also uses the present-day map to define its zones. Job counts describe positions, which may go unfilled.

## Results

The Oxnard area covers six zones with centres within 10 km of the zone containing central Oxnard. The ring covers 10–20 km. These areas cross municipal boundaries. The same six zones hold **96,988 homes** on the LA reference map.

| Run | Oxnard homes, 1900 | Oxnard homes, 2020 | Occupied, 2020 | Ring homes, 2020 | Metro homes, 1900 |
|---|---:|---:|---:|---:|---:|
| `baseline` | 85 | 50 | 29 | 22 | 381,607 |
| `limited` | 708 | 5,131 | 3,570 | 1,225 | 323,854 |
| `limited-exclude` | 85 | 74 | 45 | 1,054 | 324,782 |
| `fields` | 2,295 | 4,281 | 3,005 | 1,537 | 224,041 |
| `exclude` | 85 | 75 | 46 | 1,438 | 218,319 |
| `stop` | 2,295 | 3,339 | 2,004 | 1,156 | 224,041 |
| `intensive` | 2,295 | 12,647 | 9,521 | 4,221 | 224,041 |
| `local` | 648 | 4,625 | 3,216 | 1,182 | 313,394 |

**Starting a town.** In 1900 the smaller cap produced 673 occupied homes around Oxnard, up from five. It also reduced metro homes by 15% that year, compared with 41% under the larger cap. By 2020 the smaller cap produced 6,007,762 metro homes versus 6,013,680 in the baseline. The early divergence still matters.

**Helping neighbours.** Each exclusion run removes only the farm potential assigned to the six Oxnard zones. Including it adds about 170 homes in the ring at the smaller cap and about 100 at the larger cap. The net effect includes redistribution of the regional job budget. Other places grew even with Oxnard excluded. For example, zone 348 near Perris went from 17 baseline homes to 5,518 in `limited-exclude`, versus 5,695 in `limited`. Individual distant zones can be sensitive to the cap, so the ring comparison is the more useful local test.

**Sustaining a town.** With the larger cap, withdrawing the regional farm allocation from 1950 (`stop`) reduced occupied homes around Oxnard in 1970 from 3,447 to 794. Raising the job density to 50 per km² (`intensive`) helped, but left a large gap to the reference. The small town remained dependent on farming for decades.

**Palmdale.** All runs produced zero homes within 20 km, including Lancaster. Despite 245 km² passing the terrain test, none of the five zones had a road route to downtown LA in 1940. Relaxing the route test under the smaller cap (`local`) produced 4,398 positions there that year. The highest estimated rent was only $109 per room per month, well below the roughly $349 needed for a detached home even where water permits that density.

## Next experiment

[Ventura County’s history of the Oxnard sugar beet factory](https://rma.venturacounty.gov/divisions/planning/ventura-county-landmark-no-16-oxnard-sugar-beet-factory-site/) describes how growers pledged 18,000 acres of beets before the factory was built in 1898. Test whether a collection point can concentrate enough work to support a town. Keep the smaller job budget fixed. Move some field jobs to the cheapest reachable processing site, counting each field once. Compare the same valley before and after a player improves a freight connection. Predict more occupied homes near the better connected site and check whether non-farm employment holds up when farming contracts.

## Reproduce

From the repository root, substitute any run name in the table for `limited`.

```powershell
dotnet run -c Release --project tools/network-bench/NetworkBench.csproj -- --farm-study limited
```

The [study](../tools/network-bench/FarmStudy.cs) reports selected years to the console. It leaves the normal growth run, Explorer exports and saved city unchanged. Results above use the 351-zone map. Counts are rounded independently.
