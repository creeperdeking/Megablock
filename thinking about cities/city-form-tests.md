# Standard city form tests

Use these layouts when comparing changes to the commuting model. Open [City forms](http://127.0.0.1:5175/#city-forms) in [Traffic Lab](../tools/traffic-lab/README.md). The [reference calculation](../tools/traffic-lab/studies/city_forms.py) runs without LA data or a game save.

## Predictions to check before fitting parameters

- On a uniform plane with no edge, the reference attraction rule should approach 30 minutes at every speed. Faster travel should expand access substantially.
- A linear city should have a shorter mean than a circular city of the same developed area when its width limits the number of job opportunities. Repeating the strip removes its two ends and leaves the empty land along its sides.
- With the same circular housing footprint, four employment centres should reduce long trips compared with one downtown. The difference may depend on speed and scale.
- A model that achieves a 30-minute mean by hiding a shortage of jobs or fabricating unnecessary travel fails the comparison. Track access and the long-commute share alongside the mean.

## Reference layouts · version 2

The default test uses **Housing limits**, 256 × 256 blocks of 768 m, direct travel at 35 km/h, 100,000 workers and one position per initial worker. Attraction falls as `exp(−minutes / 15)`. Positions and workers are divisible. Every trip follows the same speed, including across empty land. There is no congestion.

| Case | Homes | Jobs | Purpose |
|---|---|---|---|
| Linear | Centred 256 × 48 strip | Equal weight throughout the strip | Test limited width |
| Circular | 12,288 blocks nearest the centre, about 96 km across | Equal weight throughout the disc | Compare against the strip at equal developed area |
| Polycentric | Same disc | Four equal 8 × 8 centres at offsets of ±28 blocks on each axis | Test several employment centres within one connected city |
| Monocentric | Same disc | One central 16 × 16 workplace district | Hold employment area and density constant while combining the four centres |
| Uniform | Every block | Equal weight throughout the square | Check the reference plane |

Use the linear and circular pair to isolate footprint shape. Use the monocentric and polycentric pair to isolate the distribution of jobs. A polycentric city in this test has continuous housing between centres. The [four-town experiment](commute-geography.md#same-four-towns-different-job-balance) tests settlements with empty land between them.

Repeat at 64, 128 and 256 blocks per side, 25, 35 and 50 km/h, and three hiring assumptions. The smaller layouts scale every length proportionally, so the built area changes while the worker total stays fixed. At 1.2 jobs per worker some positions can stay vacant. With no hiring limit, distribute trips by attraction using the same 100,000 nominal jobs without enforcing capacities. Access counts nominal positions before hiring.

Run each case with both boundaries. **Closed** ends all opportunities at the square. **Repeated** tiles the whole pattern, including its empty land, in both directions. Each copy supplies identical workers and positions. The calculation sums the weights of all copies out to at least 24 decay lengths in each direction and assigns each copy its own travel time. This also preserves trips to more distant copies of an employer. A repeated disc is a region of separated cities, and a repeated strip is a set of parallel corridors.

## Settlement options

The diagrams show the starting residential and employment footprints. The hiring ratio always refers to the initial 100,000 workers.

1. **Housing limits** is the default. After an initial match, each workplace distributes demand for homes among residential blocks in proportion to travel attraction and starting housing capacity. Each block can hold its starting population. People who cannot fit leave the city without trying another block.
2. **Fixed population** keeps everyone in place. At one job per worker every position fills.

After settlement, match the remaining workers once more with the original positions. The city keeps every job even when workers leave. All remaining workers find jobs, so the fill rate equals workers remaining divided by starting positions. With unlimited hiring there is no fill rate. Commute and access statistics weight each home by the number of workers who stay there.

| Closed city at 256 blocks, 35 km/h, one job per initial worker | Mean commute | Population kept | Jobs filled |
|---|---:|---:|---:|
| One downtown, fixed | 52.99 min | 100% | 100% |
| One downtown, housing limits | 39.15 min | 48.3% | 48.3% |
| Four centres, fixed | 32.24 min | 100% | 100% |
| Four centres, housing limits | 28.92 min | 75.9% | 75.9% |

With housing limits the single downtown retains 48.3% of workers, compared with 75.9% for four centres. Compare population and vacancies alongside travel time before judging whether a change improved the city.

### Why does the monocentric city lose so many workers?

In [City forms](http://127.0.0.1:5175/#city-forms), reset to the defaults, scroll to **Monocentric city** and select **Compare at τ = 9.4 min**. This changes τ for all layouts. The comparison value was chosen to give the closed monocentric city a mean near 30 minutes at 35 km/h.

The map is 196.6 km wide. The 12,288 residential blocks form a disc with an equal-area radius of **48.0 km**. At 35 km/h the edge is about 82 minutes from the centre. Downtown is a square 12.3 km across. A 30-minute trip covers 17.5 km, so 26.0% of the starting homes can reach at least one downtown job within that time. The coloured area on the map uses the nearest job, while the actual commute depends on who hires each worker. People can commute longer than 30 minutes.

At τ = 9.4 minutes, 86.0% of housing demand falls inside 20 km, where only 17.3% of housing capacity lies. The model rejects excess applicants at each block without a second choice. It leaves 31.3% of workers in the city. Even among those who stay, 47.8% travel longer than 30 minutes.

Run `python -B studies/monocentric.py` from `tools/traffic-lab` for an [independent calculation](../tools/traffic-lab/studies/monocentric.py) using all home–workplace pairs. It also checks how much of the loss follows from distances and capacities alone.

| Closed city experiment | Workers retained | Mean one way |
|---|---:|---:|
| Current housing and hiring rules, τ = 9.4 min | 31.3% | 29.99 min |
| Fill every home within 35 km, same hiring rule | 53.2% | 36.98 min |
| Same homes, assign nearest available jobs starting with the outermost residents | 53.2% | 29.99 min |

The last row is a feasibility check that assumes interchangeable jobs. It gives the most distant residents first choice. A separate upper bound is 54.0% at a 30-minute mean. Each trip is at least the home’s distance from the centre minus the workplace’s distance from the centre. For a given population, the smallest possible sum of those differences uses the innermost homes and the outermost job slots. Beyond 54.0% even this optimistic bound exceeds 30 minutes. The estimate applies only to these fixed housing and workplace capacities, speed and geometry.

## Changing the time scale

The **Direct travel · τ** control changes the decay time in `exp(−minutes / τ)` for job choice and residential demand. The default is 15 minutes. Compare the repeated uniform city with the uniform plane prediction of `2τ`. At τ = 19.3 minutes the prediction is 38.6 minutes. At fixed speed and population, the number of jobs within 30 minutes should stay the same.

The [browser calculation](../tools/traffic-lab/src/cityForms.ts) runs in a worker each time you open the view, change a setting or reset. It reads only [settings and geometry](../tools/traffic-lab/studies/city_form_inputs.json) and computes all ten rows and both district controls afresh. The displayed time includes worker startup and excludes the short pause while you move a slider. The district controls follow τ and keep their original speed of 35 km/h. The 128- and 256-block layouts have reflection symmetry along both axes, so the browser solves one quadrant. It keeps all cells for the 64-block disc because of ties at its edges.

## Fixed population comparison

| Layout | Closed mean | Repeated mean | Closed trips over 45 min | Average jobs in 30 min, closed | Workers with none in 30 min, closed |
|---|---:|---:|---:|---:|---:|
| Linear | 23.64 min | 24.53 min | 10.4% | 10,112 | 0% |
| Circular | 25.53 min | 25.53 min | 13.4% | 11,140 | 0% |
| Polycentric | 32.24 min | 32.24 min | 19.4% | 13,046 | 28.7% |
| Monocentric | 52.99 min | 52.99 min | 66.9% | 13,159 | 74.0% |
| Uniform | 27.96 min | 30.00 min | 16.9% | 2,285 | 0% |

The single downtown and the four centres have similar average job counts within reach. In the downtown case, many people have no nearby job while a few have access to almost every job. This is why the benchmark also measures the share with none. At the smallest size and 50 km/h, the central district gives a shorter mean than the four centres. Most of the city is already within easy reach, so the ranking from the large case should not be required at every scale.

### Can a fully developed city miss 30 minutes?

Yes, under the current rule. Remove the edge and all undeveloped land. Alternate high and low densities in 32 × 32 block districts across a repeating 256 × 256 tile. Every block has both residents and jobs. Both densities vary by a factor of nine. With matching high-density districts the mean is **28.24 minutes**. Shift jobs by one district while preserving the number of people, jobs, speed and hiring rule, and it rises to **32.77 minutes**.

This identifies a limitation of the current rule as a model of stable metropolitan travel times. The expected 30 minutes follows from a specific growth of opportunities with distance. On a continuous uniform plane, the number of opportunities in each extra minute grows proportionally to travel time. On a sufficiently long thin line the number per minute is roughly constant and the same rule gives a mean near 15 minutes. A large population alone cannot guarantee either result.

The separate aligned and shifted controls always use fixed homes. They cannot establish how the long-run distribution of homes would respond.

## Reproduce and compare

Run from `tools/traffic-lab` with Python 3 and NumPy installed.

1. Run `npm.cmd run test:forms` to check the numerical method and geometry against the version 2 reference. It contains 540 preset cases for the two current options and 270 historical cases with the commute penalty. The separate Settlement tab still offers that experiment. The two continuous-city controls run separately in the same command.
2. For a new model, reuse `layouts(n)` to hold the worker and employment weights fixed. Compare each assumption separately. Record the mean, the fraction over 45 minutes, jobs within 30 minutes and workers with no job in reach. For a solver that can leave workers unmatched, also report their number. Do not mix them into the commute mean.
3. Keep the existing results for comparison. To publish an intentional revision to this benchmark, update the version and description, run `python -B studies/city_forms.py --write`, review the differences and run the lab tests and build. This regenerates the browser inputs and a separate reference file for testing. Run `npm.cmd test` to check the browser calculation against selected reference and custom cases.
