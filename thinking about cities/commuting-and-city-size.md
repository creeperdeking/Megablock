# When should a town have a short commute?

**Traffic lab experiment · 17 December 2026**

A resident of a small town may be choosing among jobs across a large region. The useful boundary for the simulation is the set of places people can reach for work. A self-contained town is a different experiment from a town of equal size on a metropolitan highway.

## What real communities tell us

The following figures pair 2020 census populations with 2020–2024 American Community Survey estimates. The [commute measure](https://www2.census.gov/programs-surveys/acs/tech_docs/subject_definitions/2023_ACSSubjectDefinitions.pdf#page=106) covers the usual one-way trip of workers aged 16 or older who travel to work, across modes.

| Place in Alaska | Population | Mean one way |
|---|---:|---:|
| [Sitka city and borough](https://www.census.gov/quickfacts/fact/table/sitkacityandboroughcountyalaska/LFE046224) | 8,458 | 13.0 min |
| [Juneau city and borough](https://www.census.gov/quickfacts/fact/table/juneaucityandboroughalaska/LFE305223) | 32,255 | 15.1 min |
| [Palmer city](https://www.census.gov/quickfacts/fact/table/palmercityalaska/HSG495223) | 5,888 | 26.8 min |
| [Wasilla city](https://www.census.gov/quickfacts/fact/table/wasillacityalaska/INT100224) | 9,054 | 29.8 min |
| [Matanuska-Susitna Borough](https://www.census.gov/quickfacts/fact/table/matanuskasusitnaboroughalaska/COM100223), which includes Palmer and Wasilla | 107,081 | 34.8 min |

[Sitka](https://www.cityofsitka.com/media/Airport/FEIS%20Appx%20E%20-%20Noise%20and%20Traffic%20Analyses%20508.pdf#page=11) and [Juneau](https://dot.alaska.gov/sereg/projects/juneau_access/) lack road connections to the continental highway network. Do residents work locally? In the [Alaska labour department's 2018 residence-to-work table, exhibit 2](https://labor.alaska.gov/trends/dec19.pdf#page=8), 3,695 of 3,941 Sitka workers and 15,021 of 16,145 Juneau workers in the data worked within their home borough. For Mat-Su the corresponding figure was 24,315 of 42,960. Another 12,757 Mat-Su residents worked in Anchorage. These are borough-level wage records from an earlier period. They establish the broad pattern of employment, without identifying daily travel for each worker.

There is also evidence from [Yellowknife's 2021 census](https://www.statcan.gc.ca/o1/en/plus/2673-commuting-yellowknife-slice-efficiency-and-sustainability). Among workers living and working in the agglomeration, 75.5% commuted for under 15 minutes. Among those walking or cycling the share was smaller at 58.8%. Mode choice could absorb some of the time saved by proximity. The data still show many short journeys.

### How unusual is complete isolation?

[Statistics Canada, 2006 census, Box 2](https://www150.statcan.gc.ca/n1/pub/21-006-x/21-006-x2008008-eng.pdf#page=6) identified 336 census subdivisions with internal commuting and no recorded flows across their boundaries. Only nine had more than 2,500 residents. The study excluded 1,256 subdivisions with no usable flows, and counts below 20 between places could be suppressed. This is a historical test of a strict definition. A town can have a largely local labour market with some residents working elsewhere.

The regional alternatives need not be a metropolis. [Statistics Canada's 2001 analysis](https://www150.statcan.gc.ca/n1/pub/75-001-x/2008111/article/10720-eng.htm) found that of rural and small-town workers crossing a municipal boundary, roughly as many travelled to another rural or small-town municipality as to a larger urban centre.

These comparisons show that short means are plausible and small towns differ. Boundaries, geography, mode, job mix and housing costs all vary. These figures cannot determine the correct attraction parameter for Los Angeles.

## Reproduce the boundary effect

Open [City size](http://127.0.0.1:5175/#city-size) in the [traffic lab](../tools/traffic-lab/README.md#city-size). Use direct travel at 25 km/h and select the 14 × 14 row. Hold the nine local centres and uniform residents fixed. Only the surrounding jobs change. The gap is a square belt without employers. It adds travel distance to outside jobs without changing speed.

| Surroundings | Working outside | Mean for those working locally | Mean for those working outside | All residents |
|---|---:|---:|---:|---:|
| Continuous employment grid | 83.6% | 10.17 min | 33.89 min | 30.00 min |
| 16-block gap (12.3 km) | 57.0% | 10.23 min | 60.47 min | 38.89 min |
| 80-block gap (61.4 km) | 0.1% | 10.47 min | 178.42 min | 10.64 min |
| Local jobs only | 0% | 10.47 min | — | 10.47 min |

Two effects compete. Removing nearby external jobs makes outside trips longer. It also makes them less frequent. At first the added distance dominates. Eventually almost everyone works locally. The very long trips in the last fraction of a percent reflect the exponential tail. The model has no hard commute limit.

The region is an idealised plane of equal employers in all directions. This experiment measures attraction before hiring limits or household moves. It does not predict the percentage leaving a particular real town.

## Implication for Megablock

Keep the same 15-minute attraction scale. A mean near 30 minutes follows on a uniform continuous plane because opportunities in each extra minute grow in proportion to travel time. The [design principle](simulation-principles.md#the-commuting-example) uses that as a metropolitan reference. The time that people devote to all daily travel is a separate question.

At 35 km/h the 70 × 70 square gives 22.87 minutes before job competition, versus 30.00 when the grid extends beyond the boundary. Enlarging the isolated square to 98 × 98 raises the mean to 24.92. A faster road can increase access and lower the mean if there are few jobs beyond the existing edge.

On the [saved LA map](../tools/traffic-lab/studies/la-boundary.html), the southeast edge stands out. At 35 km/h, adding the surrounding California jobs increases the mean before job competition by about two seconds across the whole city. The [geography study](commute-geography.md) tests what happens inside that boundary when the same development is arranged differently and employers have limited capacity.
