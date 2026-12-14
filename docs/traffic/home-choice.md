# Phase 8C · Housing choice and land value

[Phase 8D](joint-choice.md) extends the housing decision below to include employment changes and moving expenses. The current time price is 35% of hourly pay. The half-pay and full-pay results below describe earlier experiments.

In **City simulation**, open a preview or a saved turn and choose **Housing → Land value**. The map shows occupied residential rental value at the end of the turn. Select a block to compare it with the same block before development. The **Travel & housing report** shows how many already housed households chose a longer commute and the average changes in travel, space and asking rent for that subset.

## Reading the map

For each block, multiply occupied homes in each size group by that group's asking rent, sum the results and divide by the entire block area in m². A cell is 3 m on a side. The denominator includes roads and business land. The numerator excludes business rents, vacant dwellings and unbuilt homes. The legend multiplies the result by 1,000. For example, 600 occupied homes at 0.25 medium daily wages on 300,000 m² give a map reading of 0.500. Halving occupancy halves the reading at unchanged prices.

- The city mean divides aggregate rental value by the gross land area of covered residential blocks. Grey denotes no residential estimate. Empty housing with known inventory has zero occupied value.
- Both readings use this turn's asks. The first uses the census after natural change and proven exits. The second includes moves, arrivals, retiree departures and development. Occupied equivalents use the design mix, capped by built stock. A crowded household cannot create a second rental unit.
- The estimate is a flow in game wage units. It includes the effect of buildings and density. Actual leases, sale prices, construction costs and a separate value for vacant land are unmeasured.

## How rents change

After the independent employment check, the city computes comparable rents once. It reuses expected door-to-door costs, including parking, for assigned and unassigned opportunities. The broad economic motivation for comparing travel costs, wages and local rents is described by [Albouy and Lue](https://www.nber.org/papers/w19922). The following coefficients are provisional game choices. GP-027 empirical validation remains open.

1. For a reference earner, a daily round trip of `s` seconds costs `0.35 × s × attendance / 28,800` daily wages. Weight feasible jobs by the office wage premium where applicable, parking availability and `exp(−cost / 0.045)`. The job component is `0.045 × ln(1 + weighted jobs / 1,000)`. This represents potential access across the market. It grants no job or wage.
2. Sum staffed daily visit capacity weighted by variety divided by basket price and by `exp(−round trip / (2 × shopping decay time))`. Apply available home parking for shopping. The shop component is `0.12 × daily visit rate × weighted visits / (1,000 + weighted visits)`. Actual purchasing costs, unmet visits and the separate retiree rule still use their own ledgers.
3. Start with 80% of the mean household spending limit across measured households, or the standard reserve when there are none. Add the difference between local access and mean access across residential locations. Floor this reference rent at zero. Scale it by the square root of usable area relative to 65 m². Area uses the mean design floor per dwelling in each size group, including nested templates. Where only the group is known, use 40, 65 or 100 m².
4. Blend the comparable quote with the [local marginal bid](rents.md). Set `slack = max(0, 1 − local households / built units)`. The [9D.5](housing.md) comparable weight is `0.65 / (1 + (slack / 0.10)²)`. The original control uses `0.65 × (0.10 / (0.10 + slack))²`. A large excess of units limits the influence of outside bidders. Maintain the size reserves and larger-substitute caps. Existing asks move 35% of the way from the last committed ask to the target, or halfway in the original control. An unbuilt site starts with full slack and reserve bids. Store the resulting first asks for the sizes actually built.

A preview never advances the price history. Saved reports store the estimates, moves and offers. Rewinding restores the earlier stock and asks. Older archives retain their original results and show no reconstructed land layer. Frozen, non-developing comparisons retain local-only rents.

## Choosing a home in the housing-only comparison

[Development](development.md) still gives priority to retiree needs and unmet housing. For a household already fitted to an affordable unit, compare each affordable size at each accessible destination with its fitted size at home. The household values extra space with diminishing returns. The change in daily value is

```text
current ask − alternative ask
+ 0.8 × spending limit × ln(alternative area / current area)
+ alternative shop value − current shop value
− 0.35 × (alternative seconds − current seconds) × attendance × sum of earners' daily pay / 28,800
```

Each commuting hour is valued at 35% of the earner's hourly wage on an eight-hour workday. With full attendance, an extra 30 minutes per workday costs 2.1875% of one earner's daily wage. Two earners contribute both wages. The time cost affects preferences only. It never debits the budget a second time. Job access affects market rents, while the household compares the commute to its representative workplace once.

- A positive gain attracts `gain / (gain + 0.15 × spending limit)` of the fitted group. A smaller gain attracts proportionally fewer movers. There is no minimum time saving or commute length. The 40–75 minute mean is a review band only. A prospective job still requires an expected combined trip of at most 5,400 seconds.
- Each origin retains its largest assigned workplace and the existing mobility cap. Compare all eligible addresses and sizes before awarding up to eight grants per group in descending order of benefit. Each grant debits exactly the selected size. New arrivals compare prospective pay and housing benefits across addresses for up to eight nearby employers per address. No new trip or job is credited during development.
- Moves are statistical. The destination receives a proportional population and skill mix. Workers are matched afresh the next turn. The commute changes shown for movers describe the choices at decision time. They cannot predict the eventual job or realised trip. The model currently represents neighbourhood amenities through retail access.

## GP-087 verification

The fast fixtures cover longer commutes for lower rent, more usable space and improved shopping, including a better home outside the nearest eight. They also cover the inclusive budget, unreachable jobs, smaller time savings on both sides of an hour, price history, occupancy and absolute area, previews, saving, loading and rewind.

### Full-wage follow-up

With one hour of pay per commuting hour, the original 32 to 48 m² studio upgrade in GP-087 still attracts workers for 20 additional minutes. For 70 extra minutes the same offer at full pay loses to staying home. A sufficient rent saving restores demand at exactly 5,400 s. At 5,400.01 s even that offer remains unavailable. This distinguishes the price of travel time from the hard work limit.

The following compares one in-memory run of `HomeChoiceTests.UniformTurns` with the last half-wage sequence below. Same starting city hash, working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`, fractional hiring with spillback and adaptive routes, 600 s intervals. Each row represents a different turn, with both scenarios allowed to develop independently.

| Year | Mean min at half pay | Mean min at full pay | Hires below 90 min at full pay | Voluntary moves at full pay | Longer at half pay | Longer at full pay | Extra min at full pay |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 33.7 | 33.7 | 99.2% | 9,510 | 2,467 | 660 | 14.6 |
| 2010 | 39.0 | 38.8 | 95.8% | 11,322 | 2,124 | 724 | 20.3 |
| 2012 | 38.8 | 41.7 | 93.0% | 9,814 | 1,375 | 183 | 18.1 |

The share of voluntary household moves accepting a longer expected trip fell from 19.0% to 5.1% over the sequence. Counts are fractional, summed before rounding. They represent decisions across turns and may include repeat movers. None of the three assignments settled. The opening commute is identical because housing updates follow hiring. By 2012 the full-wage run had 217 blocked roads versus 200 previously and about 23,974 hires above 90 minutes in the independent check versus 10,065. The higher citywide mean therefore warrants caution even though it falls inside the review band.

At full pay, unmatched workers numbered 62,370, 61,148 and 60,072. Vacancies numbered 112,533, 94,835 and 83,775. Each turn had less than 0.000002 pending vehicle equivalents, zero held or deferred and under 0.000001 unmet shopping visits. Capture through in-memory commit took 49.4, 24.3 and 26.9 s with 329, 325 and 322 MB allocated on the test thread. Other builds and tests overlapped this run, limiting runtime comparisons.

The full-wage rerun of `HouseholdTests.VitalMetropolis` used the same two input hashes and queued method as below. Of 487,532 voluntary moves, 420,788 accepted a longer commute. Those households gained 41.3 m² and paid an estimated 7.8% of a daily wage more in rent for 23.7 additional minutes, down from 28.8. The opening employment, commute and queue results matched the half-wage run and remained unsettled. One run took 149.2 s through commit, including 1.37 s of development after pricing, with 8.94 GB allocated and peak working set 1.60 GB. These single observations cannot establish a change in runtime.

### Earlier half-wage measurements

Release build on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. These are local statistical estimates using 600 s intervals. Each timed observation starts before snapshot capture and ends after in-memory commit. It includes the economic pass and independent travel review, excludes file I/O and rendering, and reports cumulative managed allocations on the test thread. Timings are individual observations on a shared machine. These experiments do not load physical trips.

**Uniform zoning** used `HomeChoiceTests.UniformTurns` with fractional hiring, spillback and adaptive routes. Opening city SHA-256 `1B8564CAB70832D73ED85BF1239800756FC8617C49AF9A2B80EE32B19BFDDBC2`. One sequence of three consecutive turns per run, repeated once during development. The table shows the last run. Rental changes are expressed as a share of one medium daily wage. Extra time and rent changes cover voluntary movers accepting longer commutes.

| Closing year | Mean commute | Hires below 90 min | Voluntary households | Longer | Extra time | Rent change | Runtime | Allocated |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 33.7 min | 99.2% | 9,333 | 2,467 | 29.1 min | −5.7% | 13.2 s | 329 MB |
| 2010 | 39.0 min | 95.2% | 10,261 | 2,124 | 21.3 min | −4.5% | 9.0 s | 325 MB |
| 2012 | 38.8 min | 97.1% | 11,757 | 1,375 | 26.3 min | −4.8% | 11.1 s | 325 MB |

No mean reached 40 minutes. All three assignments remained unsettled. Unmatched workers numbered 62,370, 64,785 and 63,934, with 112,533, 94,649 and 82,585 vacant positions. Each run ended with less than 0.000002 pending vehicle equivalents, zero held or deferred and fewer than 0.000001 unmet shopping visits. The design offered no area difference for the longer commutes. Growth, staffing and congestion also change between turns, so changes in citywide means cannot be attributed to housing alone.

**Metropolis** used `HouseholdTests.VitalMetropolis` with 2,000 blocks, 10 million opening residents and queued capacity on fixed routes. Input SHA-256 `19A787B6B0E241184516E0E2C84F3733750E14E244AEE4EE1F2C70D1E21387C6`, dwelling mix SHA-256 `73C53A20768054533B8CA839C09C68CA19965856E39E655E65915484D9088E4E`. Two one-turn runs during development took 102.7 and 96.8 s. The last allocated 8.94 GB with a process peak working set of 1.63 GB. Development after pricing took 2.58 s. The 462,978 voluntary households accepting longer trips out of 523,408 voluntary movers gained 39.9 m² on average for 28.8 additional minutes and rent higher by 7.8% of a daily wage.

The metropolitan mean was 27.6 minutes. About 99.92% of hires were under 90 minutes, covering 75.64% of all positions. There were 3,785,000 hires to the nearest thousand, about 1.16 million unmatched workers and 1.22 million vacant positions. The estimate remained unsettled. No pending or end-of-day reservation backlog remained. Metering residual was 7.34, deferred demand 30,110, six spillback risks and fewer than 0.000001 unmet shopping visits. This method omits spatial spillback.

**Matched opening cities** were also run through `SpillbackTests.FractionalLayouts`, once per method on each of two working-tree snapshots. The same three city files were used throughout. A separate intersection geometry change between snapshots affects curbside parking. The final IntersectionLayout Git blob was `b3d4237e711b5b8c2945a34f1bfe82ef29cb21bf`. The largest first-turn mean difference from the earlier 8B results was 0.078 seconds. This comparison cannot isolate the effect of housing. The final observations cover capture and calculation only, excluding commit.

| City | Mean with spillback | Mean with fractional hiring and spillback | Seconds respectively | Allocated MB respectively |
| --- | ---: | ---: | ---: | ---: |
| Uniform zoning | 37.5 min | 33.7 min | 10.8 / 10.1 | 271 / 323 |
| Separated zones | 21.4 min | 21.5 min | 4.9 / 3.6 | 702 / 1,042 |
| very separated | 54.6 min | 41.5 min | 2.5 / 2.5 | 199 / 241 |

Only the fractional Separated zones run settled. Both very separated means fell within the band despite 197,628 and 213,338 unmatched workers and 155,803 and 148,103 unmet visits respectively. Both other layouts had fewer than 0.000001 unmet visits. Across all six runs held and deferred quantities were zero and pending demand stayed below 0.000002. Separated zones city SHA-256 `75FFEDB4D7D035B7431019607B52CE291A05AAD4B23F7F7E79F326056D816330`, very separated `D77768D186EC1502109A49F26E333B6CB3503C9C730F28B0A6DC1D3415E4DCD3`.

To reproduce, set `MEGABLOCK_BENCH=1` and `MEGABLOCK_RESULTS` to an output folder. Run the Release test project filtered to `HomeChoiceTests.UniformTurns` or `HouseholdTests.VitalMetropolis`. The first requires the named local save and its template library. The second generates its own inputs. The results are written to `uniform-turns.json` and `vitals.json`.
