# Why a large map can have short commutes

**Traffic Lab · 17 December 2026**

[Open the saved LA boundary map](../tools/traffic-lab/studies/la-boundary.html) · [City size experiment](commuting-and-city-size.md) · [Calculation](../tools/traffic-lab/studies/commute_geography.py)

## What we expect

Hold the 196.608 km map, travel speed, attraction rule and total numbers of workers and jobs fixed. If the developed footprint matters more than the map edge, we should see the following.

1. Replacing the developed area with a narrow strip or widely separated towns should shorten commutes relative to one large square with the same developed area. Modest gaps may lengthen commutes while the other towns still attract workers.
2. With the same homes and the same number of employment blocks, spreading jobs across several local centres should shorten trips compared with one downtown.
3. If the shape of the LA footprint explains the result, giving every developed block equal housing and employment should still produce a short mean. If the uneven distribution of homes and jobs matters, restoring their imported weights should change the mean further.
4. If short trips depend on nearby employers hiring unlimited workers, enforcing job totals should lengthen trips, especially where the number of residents and jobs in a district differ.
5. In four identical towns, shifting jobs to one side of the map should have a much stronger effect when each employer has a hiring limit. With half the workforce on each side and 60% of jobs on the right, at least 10% of workers must cross the gap at full employment.

The gameplay test is whether a workplace moved closer to homes still saves commuting time and whether a residential district with few jobs still needs connections to other districts.

## What changed in LA

The [saved interactive map](../tools/traffic-lab/studies/la-boundary.html) compares the jobs on the imported development blocks with the same set plus outside California jobs. Select a neighbourhood to see how much of its attraction comes from outside. The purple blocks show a sample of the surrounding employment geography along the southeast edge. The calculation includes outside jobs in every direction.

At 35 km/h the external share is **0.62%** averaged across residents. Opening the boundary changes the estimated commute from 24.77 to 24.80 minutes, about two seconds before rounding. For the first metropolitan test, keep the map closed. Treat changes around Lake Elsinore, Menifee and Perris cautiously.

The larger effect comes from how jobs **inside** the map are allocated. All runs below keep the same relative distribution of residents and jobs on the 12,726 development blocks.

| Hiring assumption | One-way mean | Share over 45 min |
|---|---:|---:|
| Attraction alone, no limit on hires | 24.77 min | 12.83% |
| 2.00 jobs per worker | 24.91 min | 13.02% |
| 1.50 | 25.55 min | 13.84% |
| 1.20 | 26.15 min | 14.58% |
| 1.10 | 26.70 min | 15.30% |
| 1.05 | 27.12 min | 15.88% |
| 1.00, every position filled | 27.68 min | 16.63% |

With one position per worker, the average is close to the 27.96 minutes for the entire 256 × 256 square uniformly populated and employed. With spare positions, a worker is more likely to find a vacancy nearby. The model fixes homes, so it cannot tell us how many people would move away.

## Same amount of development, different shapes

Every configuration below has 12,544 developed blocks. Each developed block has the same population and number of jobs. All jobs fill. Even the most distant town remains accessible by direct travel.

| Layout | Mean | Share over 45 min |
|---|---:|---:|
| Spread almost evenly across the whole map | 27.92 min | 16.78% |
| One 112 × 112 square | 25.42 min | 13.26% |
| One 224 × 56 strip | 24.24 min | 11.44% |
| Four 56 × 56 towns, 6.1 km gaps | 25.11 min | 12.93% |
| Same towns, 18.4 km gaps | 23.41 min | 10.93% |
| Same towns, 36.9 km gaps | 21.68 min | 7.68% |
| Same towns, 73.7 km gaps | 21.14 min | 6.99% |
| Sixteen 28 × 28 towns, 30.7 km gaps | 16.92 min | 3.76% |

At 35 km/h the 15-minute attraction scale corresponds to 8.75 km. On a continuous plain each extra minute brings a wider ring of opportunities. That growth offsets the falling weight of each job and yields the familiar 30 minutes. At the edge of a strip, much of the ring is empty. In a separate town the next large group of jobs may be many decay lengths away. Extra blank map area adds no opportunities.

The nearly uniform arrangement is an important control. Spreading the same development thinly over the whole map almost reproduces the fully developed square. **The way opportunities accumulate with distance matters more than the percentage of land developed.**

## Same four towns, different job balance

Use the four towns with gaps of 18.4 km. Half of the workers live on each side. All four towns keep their homes and workplaces. Only the number of positions per workplace changes.

| Job split, left / right | Unlimited hires | Every position filled | Over 45 min with every position filled |
|---|---:|---:|---:|
| 50 / 50 | 23.35 min | 23.41 min | 10.93% |
| 45 / 55 | 23.37 min | 25.02 min | 13.47% |
| 40 / 60 | 23.43 min | 28.04 min | 17.88% |
| 30 / 70 | 23.71 min | 35.58 min | 27.62% |
| 20 / 80 | 24.34 min | 44.19 min | 37.32% |

At 30 / 70, at least one worker in five must cross the gap. A model that lets a few nearby employers hire everyone hides most of the cost of this planning decision. This makes the four towns a useful regression test for any simplified hiring rule.

## Same homes, different employment centres

Hold the 112 × 112 residential square fixed. Group 256 employment blocks into equal centres, one in the middle of each equal-sized district. The one-way means with all positions filled are **54.50, 31.54, 25.54, 25.24 and 25.36 minutes** for 1, 4, 16, 64 and 256 centres respectively. The largest gains come from the first few centres. Additional subdivisions have little effect once several alternatives are already near most homes.

## Separating the LA footprint from its densities

Keep the same developed blocks in each run. Flat means the same weight for every developed block, including places where the imported value was zero. In each column total jobs and workers are unchanged across layouts.

| Residential weights | Employment weights | Unlimited hires | Every position filled |
|---|---|---:|---:|
| Flat | Flat | 24.35 min | 24.20 min |
| Imported | Flat | 24.20 min | 35.78 min |
| Flat | Imported | 26.38 min | 42.85 min |
| Imported | Imported | 24.77 min | 27.68 min |

The footprint alone gives a short commute. The two imported distributions also line up much better than either does with an artificially uniform counterpart. Flattening just one side can force large cross-city movements. These deliberately extreme tests give no basis for treating an empty industrial block as potential housing in the game.

## Reproduce the study

From the project root, run `python -B tools/traffic-lab/studies/commute_geography.py` with NumPy installed. The synthetic cases work without the [local LA placement data](../tools/la-preview/README.md#inputs-and-method). The LA runs use the original resident and primary job estimates for placed blocks in `tools/la-preview/out/tiles.csv`. The offline boundary map contains its own data.

The four-town test and all LA calculations use 768 m blocks, straight-line travel at 35 km/h, and attraction proportional to `exp(−minutes / 15)`. Workers follow residential population in proportion. The ratio scales employment independently of that population. Neither the actual workforce nor the vacancy rate is inferred from these counts. There is no congestion, housing penalty, relocation or commute cutoff.

The script uses zero-padded convolutions to sum travel weights. Each home allocates its whole workforce. An employer above capacity receives a smaller weight until the jobs fit. With one job per worker this is the same balancing calculation as Uniform employment. The script checks an explicit small matrix, a two-employer capacity example and the 70 × 70 lab result. The reported means are model predictions, not observed commute times.
