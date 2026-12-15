# GP-166 · Live fractional offers and candidate weights

Version 1.8.0 adopts the [GP-165](contracts.md) target of 64 with completion for the live developing fractional spillback method. Preview and Next turn share the same allocator. Saved records retain their original parameters. The new network key prevents earlier expectations from seeding this policy.

The target applies per home and skill to each large wage auction. All eligible weights still contribute to the sum that determines sampling probabilities. The draw is stable for the home and slot. Remaining workers who can still bid get one full auction before exchanges. The allocator keeps earlier pay bookings, rechecks actual openings and applies road limits to the merged result. This neither caps final pairs at 64 nor declares an omitted offer inaccessible.

## Candidate evaluation

Read both travel rows once per bidding home and use the existing intersection of open slots, priced reach and pay willingness. Check trial exclusions by slot. Adjacent slots at the same site share the road answer within a row. A new refill gets a new check. The second auction refreshes vacancies and reuses the index. Keep slot IDs and decay in scratch and build weighted bid records only after the draw.

Cache ordinary decay by home and site within a single price snapshot. A different decay time, a nonzero wage premium or an uncached row uses the direct formula. No sampled correction enters the cache. Limit the double payload to 64 MiB per price snapshot and allocate rows only for bidding homes. No cache crosses a repricing. This trades memory for fewer exponentials and keeps the full ordered gravity sum.

### Isolated comparison

Six paired measurements per layout, alternating order after one warm-up per arm. Synthetic 768 homes, two sector slots per site, five tiers with changing premiums, two vacancy masks. Times include index construction, masks, candidate enumeration and gravity sums. Exclude road grants, sampling, auctions and feedback. Both implementations matched the ordered sum checksum on every run. The row implementation allocated 5.81 MB per sweep versus 1.07 MB for the scalar implementation.

| Layout | Candidate visits | Reused factors | Scalar median | Row median | Time reduction |
|---|---:|---:|---:|---:|---:|
| Dense | 7,864,320 | 4,128,768 | 297.30 ms | 202.24 ms | 32.0% |
| Separated | 4,182,320 | 2,195,718 | 203.04 ms | 144.98 ms | 28.6% |

### Dense Los Angeles district

One cold synchronous Release run on the GP-165 input (253 placements and 298 areas), .NET 8.0.34 x64, 144 daily bins of 600 seconds. Snapshot through in-memory commit including profiling took 42.19 s. Build, input load, fingerprints, UI and history writes are excluded. Cumulative managed allocations were 4,856 MB and process peak including load was 681 MB. Work proposals took 4.10 s. The earlier sampled run took 64.56 s overall and 8.36 s in proposals. Unrelated stages varied substantially, so the single timing pair cannot establish a whole-turn speedup.

The live run reused 26,727,855 gravity factors across 58,912,555 indexed candidate visits including completion. It omitted 44,665,500 offers in sampling, processed 14,493,386 accepted slot contracts over the turn and ended with 75,471 home/site pairs. Normalizing only the new warm-start suffix in a separate diagnostic hash reproduced the GP-165 second-auction result exactly. The live key is unchanged by that diagnostic.

All 399,649.50 hires were below 90 minutes after review. Mean outward and return costs were 628.38 and 704.94 s. There were 33,026.02 unmatched and 21,150.20 unresolved workers, 63,377.16 vacancies, 158,390.33 served visits and 113,905.10 unmet visits. The district **remained unsettled after 30 updates**. Queued and outstanding estimates were under 5e-9, held, deferred and residual road offers were zero. The earlier increase of 65.84 unresolved workers versus full offers remains. Physical stranded stock, independent calibration and full LA turn time are unmeasured.

### Bridge decision

One evolving 200-placement solve per layout and exit setting. All four settled after nine updates. The original district never exceeded the live sampling threshold. The distributed case puts 5,000 residents and 500 shop jobs on every site and 3,500 office jobs on each eastern site. Compare the same highway with and without its eastern exit.

| Layout | Western hires | West to east hires | Skipped offers | Citywide jobs below 90 min | Unmet visits |
|---|---:|---:|---:|---:|---:|
| Original, divided | 100,000 | 0 | 0 | 348,814.49 | 20,731.96 |
| Original, connected | 110,031.52 | 10,446.43 | 0 | 359,500.20 | <1e-9 |
| Distributed, divided | 50,000 | 0 | 863,972 | 287,743.97 | 123,572.48 |
| Distributed, connected | 60,068.90 | 10,446.43 | 3,642,325 | 297,731.44 | 117,055.39 |

The exit improved western hiring in both cases. Unresolved hiring was below 0.001 in all four. GP-165 found a 23.86% shopping difference at the more aggressive target of 12. Neither bridge comparison establishes retail equivalence to full offers when sampling is active at 64.

## Reproduce

Run separately from the project root. Local evidence is in `tools/la-preview/out/contracts/{live,weights,wide-tests}.log`. The working tree was based on `a40efef`. City, library, district and original bridge SHA-256 values are in [GP-165](contracts.md).

| SHA-256 | Value |
|---|---|
| Model and Io | dba297088e7e627764875280b98e42de3ba6eac75575a6c7678421b485ea3dd0 |
| Distributed, connected | 999AEA8C48FED110E0EF2A2F88CD25D2DFE448F01BFACF4CBF8E6D091E34653E |
| Distributed, divided | A995A786F201F403EC258EEA2107648D59A7B988577579C5B17F632913A87F56 |
| District outcome | 0689DF3033B7F49E5BB81B9662830B06B04270AB652E7B9DD3D69925E1C3345B |
| District outcome with GP-165 key | 5318F4F2A634C41B004F1F990BC48550E28DEA7F61C051734C0B64E3B050F713 |

```powershell
python tools/la-preview/benchmark/run.py --weight-kernel
python tools/la-preview/benchmark/run.py --district --fingerprint data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
$env:MEGABLOCK_BENCH = "1"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~ContractStudyTests.LiveBridge|FullyQualifiedName~EmploymentCandidateTests|FullyQualifiedName~DecisionStudy.DefaultTurn|FullyQualifiedName~ParameterTests.Catalog" --logger "console;verbosity=detailed"
```
