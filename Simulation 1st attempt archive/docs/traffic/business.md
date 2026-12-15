# Business access and operating viability (9B and 9C)

Open **City simulation → Preview turn → Business**. The first six maps continue to show the office and shopping estimates. The next six use the final assignment in a developing turn. Select a block for the qualification mix, local sales, staffing, exposure to closure and idle capacity. **Growth → Jobs ±** shows openings minus closures, also available on the main map for the last turn. The original, unchanged economic report remains available on rewind.

## Reading the maps

| Layer | Quantity |
| --- | --- |
| Labour | Effective workers able to reach this block within the daily 5,400-second work budget. The detail splits the undiscounted eligible pool by attained skill. |
| Customers | Time-weighted potential daily shopping visits from residents, before destination capacity and competition. |
| Businesses | Nearby filled jobs weighted by meeting time, including local activity. The detail separates office staff. Employment is the proxy for establishment size. |
| Retail use | Daily visits received divided by staffed, floor-limited and parking-limited capacity. |
| Viability | Share of existing positions supported by staffing and, for retail, daily visits. |
| Idle space | Built workplace capacity remaining without active positions after this turn, measured in job spaces. |

All placed blocks get a market estimate, even empty sites. A potential customer or worker can appear in many overlapping catchments. Never sum them to obtain city employment, sales or trips. For the labour and customer maps the weight is `exp(-roundTripSeconds / (2 × tau))`, using the corresponding work or shopping setting. Both directions must be accessible. The worker pool includes the applicable origin and workplace parking shares. Customer potential discounts origins without home parking and describes demand before competition for visitor spaces. Meeting access uses the office model’s ten-minute one-way half-life. The calculation reuses existing OD costs once after hiring. It adds no route searches or dense time arrays.

## Retail demand and viable activity

- A staffed retail position can serve **two modelled visits per day**. Existing active floor, visitor parking and employee constraints still apply. The visit request rate is unchanged. Historical fixed-stock controls retain 20. The planning cache distinguishes the two calibrations.
- A commercial position needs **1.5 daily visits** to remain supported. That corresponds to 75% of unconstrained service capacity. A shop with 40 staffed positions and 30 daily visits can support 20. The remaining 20 are at risk. Price and variety still affect where customers shop.
- A proposed shop can serve unmet demand or attract customers from an inferior offer. Use the existing shopping cost including return time, price and variety. For a cost improvement of `d` seconds on the one-way scale, a fraction `1 − exp(−d / tauShop)` of the incumbent's visits is contestable. Equal or worse alternatives win none. At most eight alternatives compete per origin, best first. Each visit can back at most one expansion. Capacity already supplied by active retail is deducted first. New premises can bring on-site parking. These estimates give no current sales or traffic credits.
- Openings still require a labour or arrival proposal, suitable zoning and room under the existing per-turn construction bound. Actual hiring and shopping are evaluated next turn. Within a mixed block, new jobs follow the offered sector mix.
- Staffing support counts filled positions and existing vacancies claimed during the household decision. Office and retail staffing come from the hiring model. Remaining ordinary staff are apportioned over industry, services and other jobs. Ordinary vacancy claims are shared proportionally. For retail, both labour and sales must support each position. The larger shortfall counts once. Material unresolved allocation or missing costs defer the affected test. An unsettled travel estimate remains provisional.

## Vacancy history

1. At the first close, record unsupported positions separately for each sector. Repeated previews have no effect.
2. At the second consecutive close, deactivate only the amount still unsupported. This releases premises. No residents are removed by this operation.
3. At the third close, record capacity still idle after reuse. New closures have their own grace period.
4. At the fourth close, remove only the persistent idle amount. Zoning remains available for future construction.

Thus four years of weak demand can close positions and four further years without reuse can remove the premises. Reoccupation consumes available space in the same sector before construction. Older saves start without a pending observation. Replacing employment stocks manually or changing their design capacity resets the observation. Save, reload and Previous turn preserve the two stages and the recorded market observations. The active and built stocks balance independently against gross openings, closures, new construction and removals.

## Scope and validation

The operating support test uses staffing and visits. GP-094 and GP-095 in the [registry](validation/scenarios.json) cover reachability, competition, staffing, sales, parking, recovery, reuse and the four-turn sequence. GP-096 runs a local Uniform zoning preview using `MEGABLOCK_BENCH=1` and the `BusinessTests.Uniform` filter. Independent empirical validation remains NOT_MEASURED (GP-027).

## Office and retail rents (9D)

In **City simulation → Preview turn → Business**, choose **Office rent**, **Retail rent**, **Office margin** or **Retail margin**. Select a block to see the inputs. A unit is one medium-skill base wage per working day. A rent of 0.18 costs 18% of that wage for one job space. Margin is the estimated daily surplus per active space after payroll and asking rent. Negative values indicate losses. The maps show estimates for the opening premises before development.

The rent layers also quote a prospective price on sites without that use, including unzoned sites. A quote never grants permission to build, customers, parking or a lease. Margin requires active positions. The city means weight complete quotes by active positions in that sector. A loss count includes all such positions in blocks with a negative sector margin. Historical reports without quotes retain their original layers.

### Calculation

The following are provisional game parameters. These are relative estimates without empirical calibration or a cash ledger.

1. Convert a catchment of size `x` to an access factor `x / (x + scale)`. Office location uses the average of effective labour (scale 100,000) and nearby staffed office jobs (40,000). Retail uses potential daily visits (20,000). These separate rent scales maintain a price gradient between large catchments. Productivity, pay, variety and basket-price models retain their original scales.
2. Office use is filled positions divided by 90% of built office spaces. Retail use here is served visits divided by 1.5 times built retail spaces. These include idle premises in the denominator. The separate **Retail use** map compares visits to staffed service capacity. An unbuilt site has neutral use of 1.
3. Target rent is `0.15 × (0.5 + 2 × access²) × (0.5 + 0.5 × use)`. Reference access of 0.5 and use of 1 give an ask of 0.15. The first measured ask equals the target. Subsequent asks move halfway from the previous committed quote toward the new target, including when continuing an older save. A preview never updates history. The calculation defers a quote on incomplete labour coverage and additionally requires assessed sales for retail.
4. Payroll is the actual indexed wage bill of the estimated assignment by workplace and qualification. Ordinary hires are attributed to retail using the same within-tier share as retail staffing. Office value added is 1.09 times staffed base pay before the location wage premium, multiplied by office productivity. Each served visit contributes `(0.85 + 0.15) / 1.5` after goods costs. This makes 1.5 visits break even for a reference retail employee earning 0.85 medium wages at reference rent. This wage is close to the estimated qualification mix in Uniform zoning. Actual qualification mix, staffing and local rent can put the estimated break-even point elsewhere.
5. Margin is `(value added − payroll) / active positions − ask`. Active positions incur rent even when unstaffed. Idle premises lower asking rents and incur no tenant payroll or rent. Construction, financing and landlord costs are outside this estimate.

Payroll is accumulated over existing hiring slots. Pricing uses one pass over the existing block estimates and adds no routing or feedback rounds. Saved turns carry the estimates, including the previous quote for the next preview. In the historical 9D control, quotes have no effect on decisions. Phase 9E uses them in developing turns as described below. Changes in those outcomes in the [controlled zoning experiment](uniform-interventions.md) occurred under 9C.

The [calibration review](calibration.md) targets a surplus of 0.05–0.10 daily wages per active space in healthy, established districts. There is no margin floor or ceiling. GP-097 checks access, vacancy, missing data, payroll, margins, preview stability and rewind. GP-098 repeats the five zoning cases, GP-099 covers retirement location choice and GP-100 checks business calibration. See the [validation instructions](validation/README.md).

## Local review of Uniform zoning

GP-096 used the 367-block 2006 opening state on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The city SHA-256 was `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C` before and after the preview. The final Release run took 72.61 seconds for snapshot construction and calculation through development, excluding save loading, commit and UI. Development took 1.34 seconds. The calling thread allocated 1,026,988,848 bytes cumulatively. One earlier pass before tightening prospective parking took 109.64 seconds and produced the same totals. These are local observations with different background load.

- Of 220,919 active retail positions, 155,179 were staffed. Estimated capacity was 310,358 daily visits. All 235,623 requested visits were served to rounding, for 75.92% capacity use. Unmet visits were zero and unresolved visits were below 1e-9.
- An estimated 5,891 visits could switch to more attractive sites. The development proposal opened 2,946 positions. Another 73,570 retail positions were at risk. There were no closures or workplace removals on the first observation.
- Fractional hiring with adaptive routes and spillback reached the 30-round ceiling **unsettled**. Of 340,855 filled positions, 97.85% were strictly below 90 minutes and 7,315 were above budget in the independent review. The mean was 44.87 minutes. Service used 144 ten-minute bins with no physical propagation step. Maximum analytical service excess was below 1e-7. The independent review had less than 0.000002 queued demand, zero held demand and zero deferred requests. Physical stranded stock and empirical accuracy were not measured.

## Retirement housing equity (GP-110)

The [Los Angeles Housing Needs Assessment, table 1.12](https://planning.lacity.gov/odocument/80dad37f-f499-4a28-893f-001e18e6fabd/Chapter_1._Housing_Needs_Assessment.pdf#page=26) reports roughly 58% ownership among older households using 2019 ACS estimates. The game splits each retired household group into **58% owners and 42% renters**. It applies the same assumption to a retiree living with relatives. There is one allowance per household, including a couple. Tenure is estimated anew in each census. It does not record individual deeds, inheritances, debt or who sold a property.

[US Census QuickFacts for Los Angeles city](https://www.census.gov/quickfacts/fact/table/losangelescitycalifornia/HSG860222) gives 2020–24 monthly medians of $1,933 for gross rent and $1,001 for owners without a mortgage. These are different homes and populations of all ages. The roughly 48% gap gives a scale for an experiment. Applied to the GP-109 closing mean ask of 0.389, it suggests about 0.187 medium daily wages. Use **0.18** as a first housing-only credit, kept constant when moving. Mortgaged owners may have substantially higher costs. This is a deliberately simplified estimate and the game applies the same parameters to earlier years.

| Modern independent household | Renter limit | Owner limit |
| --- | ---: | ---: |
| One retiree | 0.174 | 0.354 |
| Retired couple | 0.348 | 0.528 |

The figures assume sufficient cash for essentials and no lag in pension income. Renters keep their original bids. Owners add the credit after the cash and income checks. Family members pool the allowance even if they move or change jobs. The credit enters the housing limit, rent estimates, joint choices and sharing pressure. It cannot cover groceries or travel, does not alter income bands and has its own field in the spending report. Cash plus shortfall plus credit balances goods, travel, housing limit and flexible spending.

An independent retiree still searches nearby first, then farther afield. A family with a retiree must meet both shopping and work limits. The 1,800-second shopping rule and four-year wait still apply. The model overlaps prior unresolved people by household type, starting with the lower bid. Owner and renter bids cannot spend the same waiting stock twice. Group membership may change between turns. Ownership is a statistical proxy, so the model cannot establish how many specific homeowners aged in place.

## Business decisions (9E, GP-111)

Use **City simulation → Business → Office margin** or **Retail margin** for the opening margin and the potential return at full use. Select a block to see the transfers. The growth report shows gross openings and closures. A position moved between sites appears once on each side. The change in active positions is gross openings minus gross closures.

* Each developing preview prices the final assignment before making offers. The office forecast takes the expected base wage for the site's required skill mix times the difference between 1.09 times productivity and the wage multiplier, then deducts the ask. Retail uses two visits times the existing contribution per visit, less the expected wage and ask. These are estimates at full use. They do not credit sales.
* Only positive forecasts qualify. Existing offices and shops must also have a positive current margin to grow. Empty sites need no realised history. Missing estimates block the affected proposal and interrupt the loss history. The previous staffing and sales checks retain their own coverage rules. Other sectors keep their existing rules.
* Two consecutive negative margins withdraw up to **50%** of active positions in that sector at the block, bounded by the previous loss stock. Recurring losses can halve the remaining stock again. A new or rezoned site starts without a prior loss. A preview never advances the clock. Positions already due to close for persistent understaffing or insufficient sales count toward the withdrawal. These independent 9C closures can exceed half. The report separates extra cuts from overlap.
* The market withholds affected vacancies first. Firms try connected destinations in descending forecast margin in the same sector. A relocation can use recorded staff who can reach the new workplace within 5,400 seconds round trip and meet its qualifications. These consume the corresponding planned tiers before ordinary expansion. Existing parking, zoning, visit and 20% development bounds still apply. Hiring and sales are checked again next turn.
* Remaining firms can recruit at the destination by taking over already supported proposals. This second pass classifies a relocation within the gross openings. It creates no extra positions or traffic. Remaining withdrawals close. The original premises can be reused before demolition after two further turns of vacancy.
* The retained staffing estimate sees only the largest recorded assignment for each home and skill. It conservatively excludes movers and job switches. Mixed ordinary employment uses the retail share. Staff support for a proposal is provisional, without guaranteed employment. Each site's loss exposure and both sides of transfers survive saving and rewind. Reports from the diagnostic-only period have no recorded operating decisions.

## Uniform zoning with both changes (GP-112)

The first two turns of [GP-109](vacancy-chains.md) provide the comparison. [GP-112 results](validation/business-equity.json) use the same 367-block opening city, both changes together and no player intervention. Cumulative flows span 2006–2010. The closing stocks reflect two developing commits.

| Measure | 9D.7 | Equity and 9E |
| --- | ---: | ---: |
| Retirees leaving | 31,145 | 19,308 |
| Arrivals | 5,999 | 2,630 |
| Net migration | −25,147 | −16,678 |
| Closing residents | 771,106 | 779,534 |
| Retirees still waiting | 39,158 | 29,338 |
| People per occupied dwelling | 2.50 | 2.53 |
| Mean asking rent, wage index 100 | 32.58 | 33.74 |
| Vacant dwellings | 2,737 | 3,653 |
| Active positions after development | 357,754 | 337,652 |

Fewer retirees left, but fewer newcomers arrived. All entrants took homes released in the second pass with existing job vacancies. In the 2010 turn, 3,515 homes were offered this way and 510 taken, compared with 3,839 and 1,809 previously. The change in homes offered explains only part of the drop. The mean ask rose and closing vacancies grew. The experiment does not isolate a single explanation for the remaining decline.

The 2010 review recorded 93,504 gross withdrawals. Of 81,004 retail positions affected by repeated losses, 60,604 were also unsupported. That leaves 20,400 additional withdrawals on these inputs. The 2,946 retail moves include 2,938 supported by the incumbent staffing estimate and 8 matched to destination recruitment. All gross openings were transfers this turn. No office position had repeated losses. The 2010 withdrawals leave idle premises available for reuse. Next-turn hiring and retail service after the contraction are unmeasured.

### Repeating the check

Run the Release test `SharingStudy.BusinessYears` with `MEGABLOCK_BENCH=1` and a fresh `MEGABLOCK_RESULTS` folder. Use `SharingStudy.VacancyYears` for the older policy. Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. The Uniform zoning input retained SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C` throughout. One final trajectory per policy. These local runs included background compilation and tests. The timer spans snapshot creation through in-memory commit, excluding loading, disk reports and UI.

| Close | Seconds | Development seconds | Allocated MB on calling thread | Mean round trip | Hires below 90 min | Hires over budget | Unmatched |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 83.46 | 2.38 | 1,262 | 44.87 min | 97.85% | 7,315 | 34,247 |
| 2010 | 96.81 | 0.26 | 1,299 | 44.77 min | 96.74% | 11,311 | 31,718 |

Both fractional adaptive spillback estimates remained unsettled after 30 rounds. Work and shopping reflect the independent review before development. These estimates use 144 ten-minute service bins and 19 metering periods, without a physical propagation step. Maximum analytical service excess was below 1e-7. Remaining queues were below 0.000002, held and deferred quantities were zero and unmet shopping was below 1e-7. Physical stranded stock and empirical validation remain unmeasured.
