# Historical LA growth calibration

Run `--test-growth-calib` from the repository root with the Release build of NetworkBench. It regenerates the 1860 city and keeps the existing camera. Both cases use 256 target growth zones, the project rivers and two-year turns. The 351-zone grid is reserved for validation.

## Population and housing

The baseline used the original 32,000-resident seed, growth engine and bulk openings. The revised case starts with 7,000 homes, 8,000 jobs, three rooms per home and one shallow landing. Counts are rounded to the nearest unit. Error is revised population minus the supplied five-county census benchmark.

| Year | Before | Revised | Census | Error | Revised homes | Revised jobs | Rent ($/room/month) | Trade score | External access |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1860 | 32,000 | 18,667 | 18,000 | +667 | 7,000 | 8,000 | 498.38 | 0.05000 | 0.3333 |
| 1870 | 67,600 | 28,113 | 22,000 | +6,113 | 10,613 | 9,689 | 333.21 | 0.06083 | 0.3782 |
| 1880 | 149,418 | 53,422 | 46,000 | +7,422 | 16,123 | 16,526 | 397.48 | 0.12626 | 0.5580 |
| 1890 | 336,491 | 107,311 | 151,000 | -43,689 | 34,717 | 33,357 | 358.79 | 0.23928 | 0.7053 |
| 1900 | 910,970 | 246,074 | 250,000 | -3,926 | 71,676 | 73,641 | 474.09 | 0.38657 | 0.7945 |
| 1910 | 1,417,095 | 513,183 | 648,000 | -134,817 | 172,802 | 164,969 | 376.31 | 0.36031 | 0.7828 |
| 1920 | 1,649,579 | 919,154 | 1,150,000 | -230,846 | 280,262 | 298,613 | 435.50 | 0.57581 | 0.8520 |
| 1930 | 2,011,240 | 1,678,942 | 2,597,000 | -918,058 | 550,831 | 581,920 | 400.28 | 0.66472 | 0.8692 |
| 1940 | 2,641,685 | 3,191,546 | 3,253,000 | -61,454 | 947,408 | 1,105,995 | 512.87 | 0.94858 | 0.9046 |
| 1950 | 4,622,569 | 4,951,660 | 4,934,000 | +17,660 | 1,783,191 | 1,908,949 | 402.89 | 1.26394 | 0.9267 |
| 1960 | 5,072,070 | 7,479,714 | 7,753,000 | -273,286 | 2,479,759 | 2,898,607 | 508.06 | 1.33402 | 0.9303 |
| 1970 | 6,333,274 | 9,944,079 | 9,982,000 | -37,921 | 3,610,504 | 4,094,251 | 467.34 | 1.38289 | 0.9326 |
| 1980 | 8,765,829 | 12,755,948 | 11,497,000 | +1,258,948 | 4,508,502 | 5,271,781 | 507.70 | 1.29803 | 0.9285 |
| 1990 | 11,697,856 | 15,055,079 | 14,531,000 | +524,079 | 5,510,415 | 6,381,219 | 491.56 | 1.21331 | 0.9239 |
| 2000 | 13,647,130 | 16,979,624 | 16,374,000 | +605,624 | 6,234,092 | 7,290,534 | 510.29 | 1.20162 | 0.9232 |
| 2010 | 15,706,711 | 17,933,810 | 17,877,000 | +56,810 | 6,717,607 | 7,856,221 | 510.76 | 1.15794 | 0.9205 |
| 2020 | 18,569,118 | 18,487,950 | 18,645,000 | -157,050 | 7,111,830 | 8,279,108 | 505.35 | 1.13620 | 0.9191 |

The worst two-year population loss fell from 2,289,787 in 2006-08 to zero. Net housing additions were positive in all ten turns from 1950 to 1970, ranging from 10,599 to 328,366. Construction still fluctuates, particularly in the 1950s. The model misses much of the 1920s boom and overshoots in 1980.

## External connectivity experiment

The prediction was that withholding the 1876 northern and 1886 eastern, northeastern and southern rail portals would slow growth through 1920. Both cases keep the same physical tracks, depots, roads and seaport upgrades. Differences are computed before rounding. The percentage uses the full case as denominator.

| Year | Full | Without portals | Fewer residents | Reduction |
|---:|---:|---:|---:|---:|
| 1880 | 53,422 | 50,984 | 2,438 | 4.6% |
| 1890 | 107,311 | 96,668 | 10,644 | 9.9% |
| 1900 | 246,074 | 180,430 | 65,644 | 26.7% |
| 1910 | 513,183 | 390,586 | 122,596 | 23.9% |
| 1920 | 919,154 | 746,977 | 172,177 | 18.7% |

Stocks and rents describe the census boundary. Trade scores include openings at the beginning of that year. The full case scored 0.05000 in 1860, 0.12759 in 1876, 0.24754 in 1886 and 0.55995 in 1914. The control scored 0.06879 in 1876 and 0.07141 in 1886.

The inflow ceiling scales with `clamp(trade / (trade + 0.10), 0.25, 1)`. The half-access point falls between the landing and the first trunk link. The freight model already floors its score at 0.05, giving isolated towns one third of the inflow ceiling. Wages gain `0.08 * ln(1 + trade)` before smoothing. Outside welfare starts at -2.42 and rises by 0.24 over 160 years. These are calibration assumptions.

Construction can use up to 24% of existing stock per turn, with a minimum capacity of 250 homes. New subdivisions can attract up to 4% of employment reachable in 45 minutes, converted at 1.18 workers per home. This limits the effect of high bids from a few isolated firms. The hiring ceiling uses 1.17 jobs per closing home and accounts for the 76% of existing jobs retained. Housing then clears again with fixed transport costs and amenities.

## Geography

The rollout uses the native alignment and groups sections between junctions into historical opening waves. Dates are two-year approximations. The comparison uses the Explorer's fixed 351-zone grid and assigns growth outside the observed footprint to the nearest mapped block.

| 2020 stock vs 2019 observation | Pearson r |
|---|---:|
| Homes | 0.493 |
| Jobs | 0.427 |
| Offices | 0.189 |
| Industry | 0.416 |

Oxnard has 157,647 homes within 10 km and Palmdale has 26,268 within 20 km. The regional population fit is stronger than the spatial fit. Office locations remain the weakest result.
