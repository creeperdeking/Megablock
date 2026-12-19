# Traffic lab

This React playground runs independently of the Godot editor and its saves. Three editable 70 × 70 maps let you inspect reachability, recruitment and residential vacancies. Two comparison views test city size and urban form.

## Try it

Open [the local server](http://127.0.0.1:5175/) while it is running, or open `dist/traffic-lab.html` in a browser after building. The latter is a self-contained offline copy.

**Sandbox** starts empty. [Uniform employment](http://127.0.0.1:5175/#uniform-employment) starts with 289 equal-weight employment centres. The purple dots occupy rows and columns 3, 7, 11, …, 67, four blocks from centre to centre. Each dot represents one relative unit of employment. At the default origin and budget, 121 dots are within direct reach and 85 are within reach by street grid.

[Settlement](http://127.0.0.1:5175/#settlement) starts with 289 employers clustered downtown. It runs the residential demand experiment described below. The other maps keep their original allocation and uniform population.

[City size](http://127.0.0.1:5175/#city-size) compares a self-contained town with the same town connected to a region. Select a row to compare residents who stay in town for work with those who travel outside.

[City forms](http://127.0.0.1:5175/#city-forms) compares linear, circular and polycentric cities with a single downtown and a uniform square. Adjust **Direct travel · τ** with the slider or type a value from 5 to 30 minutes. Use a preset speed or enter 25–50 km/h. The browser computes every comparison live, including presets, repeated selections and offline runs. The elapsed time appears above the results. Reset restores τ = 15 minutes and 35 km/h and starts a fresh run.

City forms starts and resets with **Housing limits**. Changing τ affects both job choice and residential demand. Switch to **Fixed population** to keep everyone in their starting blocks. The table shows how many workers stay and how many of the original jobs fill. The separate Settlement tab retains its optional commute penalty. See the [standard tests and reproduction instructions](../../thinking%20about%20cities/city-form-tests.md).

The [saved LA map](studies/la-boundary.html) shows how much job attraction falls outside the playable area at 35 km/h. It works offline. The [geography study](../../thinking%20about%20cities/commute-geography.md) compares different arrangements of the same housing and employment on a 256 × 256 grid.

The editable maps share origin, zoom and time budget. Each has independent marker edits and undo history. They share movement geometry with City size. Settlement and both comparison views have separate speeds.

- Use **Inspect** and click a purple employment centre to see **Employee origins**. Hover over a home to read its share of that centre’s staff and the one-way commute. The arrow keys and Enter also work when the map has focus.
- Select **Reachability** at the same centre or click any other kind of block to inspect travel times within a budget. Employment allocation can only be inspected from a workplace.
- Select **Commercial** or **Employment** and click to place centres. Placing another type on the same block replaces the marker. Esc returns to Inspect. The counters show how many centres fall inside the current budget.
- **Erase** removes markers. Ctrl+Z and Ctrl+Y undo and redo marker edits. **Reset** restores the selected view and its default settings. Reloading the page discards all edits.
- Use **+** and **−** to zoom around the origin and scroll to move around a magnified map. Click the zoom value to fit the city.

## City size

Every view starts with the same [job attraction](src/allocation.ts), `exp(−minutes / 15)`. Each additional 15 minutes multiplies weight by about 0.368. On a continuous uniform plane, the number of opportunities in successive travel-time rings grows in proportion to time, giving a mean of `2τ = 30 minutes` for direct and grid travel. A discrete grid approximates this result. A boundary, uneven development or competition for jobs can change it.

The [city size comparison](src/citySize.ts) isolates the effect of the boundary. All homes have equal population. For each home, divide the sum of weighted travel minutes by the sum of job weights, then average the resulting means over homes. This matches the expected commute calculation in Settlement before hiring limits or relocation. The experiment leaves employment capacity unconstrained and counts only residents of the selected square.

- **Local jobs only** ends the employer grid at the city boundary. **Local + regional jobs** extends the same pattern in all directions. The calculation includes at least 22 decay lengths in each direction from every home. The region approximates an unlimited plain.
- **Gap to regional jobs** removes employers in a belt around the square. Travel speed across the gap stays the same. The width changes in four-block steps to preserve the alignment of the employer grid.
- **Work outside** is the mean share of each home's job weight beyond the square. The two trip means in the detail panel use separate groups of commuters. Those staying in town can have a different mean from the self-contained town where everyone stays.
- **Access** compares the average sum of job weights per home with and without the region. A nearby centre counts more than a distant one.

At 35 km/h, compare the 70 × 70 and 98 × 98 rows with no gap. Then try the 14 × 14 row at 25 km/h and vary the gap. See [the comparison with isolated communities](../../thinking%20about%20cities/commuting-and-city-size.md) for measured results and limits.

## Settlement

Try switching **Commute penalty** off and on without changing the map. Then switch from **Downtown** to **Uniform** and try the same comparison. On the downtown map, try speeds of 20, 25 and 30 km/h. Watch the population and job fill rate alongside the average commute.

| Direct travel at 25 km/h | Population retained | One-way mean |
|---|---:|---:|
| Downtown, penalty off | 54.9% | 34.65 min |
| Downtown, penalty on | 37.5% | 28.12 min |
| Centres two blocks apart, penalty on | 53.0% | 26.56 min |
| Centres three blocks apart, penalty on | 75.0% | 25.49 min |
| Uniform, penalty on | 91.9% | 24.84 min |

Use **Occupancy** to see how much housing is occupied. Select **Commute time** for the mean one-way trip of residents in each block. Click a block to see the calculation. Click a purple employer to see where its remaining staff live. The resident and staff means can differ even at the same location. Uncheck **Markers** to see the underlying colours.

All four presets centre the same 17 × 17 array of employers on (35, 35). Switching presets replaces the employment markers and can be undone. Each employer keeps its job capacity when you add or erase markers. The slider sets the ratio of jobs to the initial workforce for 289 employers. Custom layouts also show the actual ratio. Commercial markers do not attract residents.

### Calculation

The [settlement experiment](src/settlement.ts) uses the [simulation principles](../../thinking%20about%20cities/simulation-principles.md) and the existing travel-time weights. It starts afresh for each setting. The unit of housing is one block's initial workforce, with a fixed limit of one unit in each block, including workplaces.

1. Estimate each home's one-way commute as a mean across employers weighted by `exp(−minutes / 15)`. This estimate comes before competition for jobs. The optional housing penalty has its own decay setting.
2. Allocate the initial workforce to employers. When jobs are plentiful, only employers over capacity have their attraction reduced. When workers are plentiful the same limit applies to workers at each home. This matches the smaller of workforce and job supply.
3. Each employer distributes its initial hires' housing demand across the map using those same travel weights. Sum all employers' demand per block and cap it at 100%. Excess households leave without trying another home.
4. With the penalty on, multiply that capped demand by `exp(−max(0, expected commute − threshold) / decay time)`. The defaults are 30 and 15 minutes respectively. For example, a 45-minute block keeps 36.8% of its capped demand. Individuals can still make much longer trips. With the penalty off the multiplier is one.
5. Match the remaining residents to jobs again. Count the resulting trips to measure actual residential and workplace means, jobs filled and the citywide mean. Every employed resident counts once. The outer ring is the 2,400 blocks in the ten rows or columns nearest any edge.

The population figures describe workers as a proxy for residents. Departures represent households that choose to live outside the city. This is a single pass with no rent, relocation retries or congestion feedback. Commuting time influences both job choice and settlement, so the penalty strength is experimental. The citywide mean is measured freely and may drift away from 30 minutes.

## Employee origins on Sandbox and Uniform employment

The blue map shows the percentage of the selected employer’s staff living in each block. All 4,900 shares sum to 100%. The colour scale stays fixed across centres and maps. Darker blocks contribute more staff. The table compares this centre's commute distribution with all employed workers in the city. Each row includes its lower bound and excludes its upper bound. The last row separately counts trips longer than 45 minutes.

Try comparing the initial workplace at (35, 35) with (3, 3) on **Uniform employment**. With direct travel the average drops from 28.8 to 22.0 minutes. The citywide mean stays at 24.8 minutes when you switch selection. Erase a nearby centre and watch how the remaining employers draw from those same homes.

### How workers are allocated

Each employer has one job unit. Every block, including employment blocks, supplies an equal fraction of 289 worker units. These are aggregate quantities so workers can be divided across workplaces without counting anyone twice. The uniform city has exactly enough jobs for everyone. Editing centres leaves the workforce fixed. Commercial markers have no jobs in this experiment.

[The allocation model](src/allocation.ts) weights each possible home–workplace pair by `exp(−minutes / τ)`. It alternates scaling the home and workplace totals until the relative error is below `10⁻⁸`. A neutral extra destination absorbs surplus workers, or a neutral extra origin accounts for vacancies. Each available worker can reach every workplace on this unobstructed map, so the smaller of workforce and job supply determines total employment. Unmatched workers and vacancies contribute no trips. There is no congestion feedback yet.

With every position filled at 25 km/h, the citywide mean is 24.80 minutes for direct travel and 25.84 minutes on the street grid. The reachability slider has no effect on hiring. Older results calibrated to this particular map used 19.30 minutes for direct travel and 18.03 for the grid. The editable maps hold τ at 15 minutes in both cases.

## Reachability

Every block has equal population weight, including blocks marked as centres. The reachable share of blocks is therefore also the reachable share of the population.

Each block is 768 m wide. Every direction in every block starts at 50% of 50 km/h, giving 25 km/h or 1.8432 minutes per block. The common prior is stored once in [model.ts](src/model.ts). With identical speeds throughout the city, travel time is distance between block centres divided by speed.

**Direct** uses straight-line distance. **Street grid** adds horizontal and vertical distance. Both include the origin and all blocks whose centres are within the selected budget, clipped to the map. At the initial origin (35, 35) and 45 minutes, the respective totals are 1,885 and 1,201 blocks. The time bands stay fixed as the budget changes.

## Development

Use Node.js 24 and run these commands from this directory. The development server binds to loopback. Run the build again to refresh the offline copy after edits.

```powershell
npm.cmd ci
npm.cmd run dev
```

```powershell
npm.cmd test
npm.cmd run build
```
