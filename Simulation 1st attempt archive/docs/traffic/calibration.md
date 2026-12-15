# Retirement and business calibration before Phase 9E

## What changed

**Retirees.** Staying in a suitable home is still the first choice. If that fails, residents get a first pass at suitable homes within ten minutes of their previous neighbourhood. Longer moves remain possible. [Location choice](development.md) uses five-minute bands of mean one-way travel, shared vacancy and the existing rules for income, size and staffed shops. A nearby shop must still be within a 30-minute round trip. A failed search still takes two committed turns to lead to departure. There are no age quotas.

**Businesses.** [The revised 9D equations](business.md#office-and-retail-rents-9d) target 0.05–0.10 medium daily wages per active space for representative, established businesses. These are game calibration targets. The office output multiplier is 1.09. A shop breaks even at 1.5 visits per active space with full staffing at the reference retail wage of 0.85 and the reference rent of 0.15. Strong sales can produce higher returns, and weak businesses can lose money. These estimates have no effect on hiring, growth, closures, rent paid by residents or migration.

## Frozen economic comparison

For each of the [original five cases](uniform-interventions.md), the same eight archived 9C assignments were priced first under the original 9D assumptions and then with the new parameters. The 367-block city had only one job sector per employment site. This allowed payroll reconstruction from filled job tiers and the office wage premium. Workplace pay reconciled to resident pay within 1e-6 each turn. The two price histories start without quotes, then evolve independently. These results isolate the price change from the effect of relocation.

| 2022 case | Office margin before | After | Retail margin before | After |
| --- | ---: | ---: | ---: | ---: |
| A · Unchanged | 0.303 | 0.079 | 0.236 | 0.070 |
| B · Central offices | 0.305 | 0.079 | 0.292 | 0.115 |
| C · Peripheral offices | 0.294 | 0.076 | 0.229 | 0.059 |
| D · Local shops | 0.303 | 0.079 | 0.245 | 0.074 |
| E · Central offices and local shops | 0.310 | 0.083 | 0.268 | 0.093 |

City means weight active leased positions. The baseline's retail mean starts at −0.083 in the first turn and reaches +0.070 in the last. Final retail block margins span approximately −0.44 to +0.25 in A. The central-office case supports a retail mean above the reference range. Every final office block in these five archived cases had a positive estimated margin. The fast test also checks an unstaffed, rent-paying office and a low-sales shop to cover losses.

## Developing comparison

Only D and E were simulated again from 2006. Each received the same five southern shopping sites as before. E also had five new central office sites. The figures below compare the former citywide ranking by shopping time with the new location choice. The table uses closing populations after 16 simulated years. Departures sum eight turns and can include residents who aged into retirement. Local moves cancel citywide.

| Measure | D before | D after | E before | E after |
| --- | ---: | ---: | ---: | ---: |
| Residents 65+ in the south | 46,643 | 17,012 | 48,705 | 42,460 |
| Southern share aged 65+ | 48.1% | 17.5% | 50.2% | 43.1% |
| Maximum 65+ share on one block | 95.5% | 55.0% | 95.6% | 73.3% |
| Blocks with a 65+ majority | 19 | 2 | 21 | 14 |
| Citywide population 65+ | 73,457 | 74,844 | 83,737 | 86,495 |
| Citywide retiree departures | 123,425 | 123,740 | 135,000 | 133,299 |
| Population | 792,693 | 800,998 | 887,006 | 893,752 |
| Filled positions before final development | 346,091 | 351,869 | 406,601 | 408,981 |

The 39 southern residential blocks start at map Y 37,888. The maximum share and the number of majority-65+ blocks use all occupied residential blocks. A district's aggregate share can change because of both inward moves and departures. Counts of residents aged 65+ use each closing age profile, including the effects of survival and aging.

The new rule reduces extreme age concentrations. It does not consistently reduce separation across the whole city. The dissimilarity index (half the sum of absolute differences between each block's shares of all residents 65+ and all residents under 65) falls from 0.632 to 0.605 in D and rises from 0.657 to 0.670 in E. Only 28.7% of moves in D and 23.8% in E stayed within ten minutes of the previous home. These percentages exclude people who could stay in place.

After eight turns, the retail-only case has an office margin of +0.078 and a retail margin of +0.038. The latter is below the target for a healthy district. Individual retail blocks in this case range from −0.486 to +0.325. The combined case has margins of +0.081 and +0.087. The dynamic cases include changed household locations and later shifts in demand and employment. The frozen table above isolates the pricing change.

The local-first rule cannot guarantee nearby vacancies. Single retirees and couples have different budgets. In this save all residential templates offer only family-size homes. The affordability screen compares the local family asking rent with 30% of permanent retirement income for one or two people before considering availability and shopping access. In 2022, no occupied residential block in either case passed this screen for a single retiree. Couples passed on all 39 southern blocks and on 74 of the 290 remaining blocks in D, falling to 44 of 290 in E. It is an upper bound on the number of affordable blocks, and cannot attribute an individual departure to a single cause.

## Reliability and reproduction

- Local working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. Opening city SHA-256 `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The two developing runs used isolated copies and the same .NET 8 Release harness as the original runs. [GP-098](validation/README.md) provides the five-case in-repository benchmark. GP-099 and GP-100 check the mechanisms in the fast suite.
- One completed sequence per developing case, eight two-year turns each, fractional hiring with adaptive routes and spillback, 144 ten-minute service bins per weekday. Development follows the final independent travel review. The travel estimates are statistical. Physical stranded vehicles and empirical accuracy were not measured (GP-027).
- An initial D run exposed a rounding failure when splitting all members of a cohort between several destinations. After bounding the transfers, protecting age shares and adding the neighbourhood-wide first pass, the run restarted at the original 2006 city. The incomplete run is excluded.
- All 16 turns reached the 30-round ceiling unsettled. At least 96.4% of workers in every review were strictly below 90 minutes. Final mean commutes were 40.1 minutes in D and 42.2 in E, with approximately 2,209 and 2,392 workers above 90 minutes. Held volume, deferred demand, residual offers and unmet visits were zero. Peak pending estimates were below 0.000003, unresolved workers below 0.00064 and unresolved visits below 0.0052. Stock and allocation residuals were below 2e-9, analytical service excess below 1e-7. Retiree transfers balanced to 1e-6.
- Snapshot construction through in-memory commit took 386.5 seconds in D and 287.0 seconds in E, with individual turns from 31.3 to 64.7 seconds. Development took at most 2.33 seconds per turn. Build, loading, saving results, diagnostics replay and UI were excluded. Calling-thread allocations totalled 9.13 GB in D and 9.20 GB in E cumulatively. Peak memory was not measured. Background load varied.
