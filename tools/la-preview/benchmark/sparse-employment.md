# GP-163 ? Sparse employment candidates

A home can compete for every viable opening, including a workplace with zero previous flow. Keep the same fractional hiring, wage pools, live shopping feedback, spillback, adaptive routes and quadtree. The sparse index changes enumeration only.

## What stays valid

1. Build a home-by-site bitset once for the current pair of priced travel tables. Apply the existing free-flow bound and the current combined 5,400 s rule, including equality. Preserve a legal asymmetric round trip. Leave the travel tables and the separate catchment and departure calculations intact.
2. Use that set during the best-pay search. After computing applicants, expand reachable sites into their ordered office and ordinary slots. Intersect with the current qualification and strict net-pay threshold. When even the lowest net wage at the commute limit clears that threshold, skip individual wage tests. Pay-specific willingness counts and cumulative booking limits still apply.
3. Rebuild slot eligibility after each skill tier and on the second, road-constrained match. Both change who remains available. Rebuild vacancy words at every new snapshot, including after releasing road denials. Exchanges keep the original openings and their own smaller tolerance.
4. Iterate nonempty intersections in increasing slot order. Continue to test current road room, protected trials, exact wage room, gravity weights and retries. The existing repeat-bid logic still handles shrinking vacancies inside one allocation. Repricing creates a fresh index.

For H homes, J sites and K slots in the widest tier, the main bit storage is H times (ceil(J / 64) + ceil(K / 64)) 64-bit words, plus row headers and linear scratch. On 5,638 areas and at most two slots per site that is at most 12 MB of bit payload. The current price sweep remains quadratic. Openings with broad access can still produce dense bids.

## Reading the profile

Compare `open worker slot pairs` with `indexed proposal candidates`. Both count the first proposal sweep of each indexed allocation, including road retries. The denominator uses only homes with remaining workers and slots above the vacancy tolerance. The numerator is before dynamic restrictions. Neither is the total number of bids. `work offers` includes neutral opening allocations and repeat passes. Charge `priced work access` and `work candidate index` when assessing savings. The latter is nested in `applicants`.

## Protocol

Base revision `a40efef` plus local work. .NET 8.0.34 x64 Release, one synchronous calculation, 144 daily bins of 600 seconds. Cold start from a copy of the 2019 city. Time from snapshot through in-memory publication or cooperative cancellation. Exclude compilation, input load, fingerprint serialization, UI and disk history. Cumulative managed allocations include temporary work. Process peaks include load. Timing is sensitive to competing work, memory pressure and paging.

The tests compare exhaustive vacancy enumeration with the same allocator using the index. They require exact assignments, recovery and unmatched, residual and vacant margins on both managed and mapped storage. The district fingerprint includes employment, shopping, both directional travel tables, catchments, expectations, feedback rounds without timing, census, behaviour, review and development.

## Results

### Los Angeles 2019

The full map is the target workload. One ten-minute run for each revision, using the [shared-route baseline](shared-routes.md). The new calculation considered 229,412,798 of 400,468,479 open pairs in indexed proposal sweeps. It skipped 171,055,681 (42.7%). Building the priced access and tier indexes cost 0.31 s and 3.67 s respectively and allocated 9.78 MB combined before cancellation.

| Cold opening milestone | Earlier run, s | Indexed run, s | Cumulative proposals in each |
|---|---:|---:|---:|
| Five provisional payrolls | 231.58 | 252.61 | 388,143,244 |
| First road-constrained payroll | 315.62 | 373.66 | 460,469,567 |
| Second road-constrained payroll | 375.94 | 512.43 | 527,737,468 |
| All five road-constrained payrolls | 551.50 | Incomplete | Unavailable |

Both stopped before the first feedback update. The indexed run reached fewer stages. There is **no demonstrated full-turn speedup**. Even the separate road refill request, grant and reload work took 145.72 s across five started batches in the indexed run versus 108.22 s across ten complete batches previously. These timings do not isolate the cost of the new index. Peak working sets were 7,528 and 6,824 MB, cumulative allocations 40,452 and 29,155 MB respectively. Different amounts of work prevent a memory savings claim. No result for full-city convergence, final queues, held, stranded or deferred demand, employment or unmet shopping. No save published.

### Completed district turns

One cold run per input and revision. Both outcome hashes matched exactly. All open pairs in both crops passed the indexed screen, including 63,010,923 in the dense run. The profiles are timing observations on this machine, with no reliable whole-turn gain. An intermediate dense run without the gross-pay bound took 90.40 s, including 0.976 s building tier indexes. The final shortcut reduced that stage to 0.016 s.

| District | Earlier / indexed seconds | Earlier / indexed managed MB | Earlier / indexed peak MB | Updates | Assigned | Unmet visits |
|---|---:|---:|---:|---|---:|---:|
| Dense, 298 areas | 79.34 / 93.78 | 7,967 / 7,969 | 645 / 630 | 30, unsettled | 399,715.345 | 113,505.667 |
| Suburban, 48 areas | 5.55 / 5.30 | 237.6 / 237.7 | 248 / 233 | 8, settled | 32,872.893 | 30,563.124 |

Both reported zero held, deferred and residual offers. Estimated queued and outstanding demand were each below 2e-9. These are planning estimates. No physical journey, stranded-vehicle or independent empirical measurement.

### Isolated candidate enumeration

The deterministic console fixture uses 768 homes, two sector slots per site, five tiers and two opening snapshots per tier. It repeats identical price, pay and eligibility checks in direct slot order or with the index. One warm-up each, then five paired repetitions alternating order, single thread. Include index creation, vacancy filtering, enumeration and ordered checksum. Exclude fixture setup, free-flow bounds, applicant selection, bidding, sorting, roads and all other turn stages. Managed arrays only. No time bins in this kernel. All checksums and counts matched.

| Synthetic input | Candidates | Direct median, ms | Indexed median, ms | Speedup |
|---|---:|---:|---:|---:|
| Dense | 7,864,320 | 532.45 | 121.83 | 4.37x |
| Separated | 3,972,000 | 360.31 | 148.49 | 2.43x |

The indexed sweep allocated 671,656 bytes compared with zero additional bytes for the direct sweep with preallocated scratch. These ratios apply only to candidate enumeration. Most of the time on the full map still goes to work on positive bids and road refills. Local logs are under `tools/la-preview/out/sparse` with the earlier full run in `tools/la-preview/out/tree-refill/tree-full.log`.

## Reproduce

Run separately from the repository root. The full city has a ten-minute cancellation request and a low-memory guard. Do not fingerprint the full city.

```powershell
python tools/la-preview/benchmark/run.py --candidate-kernel
python tools/la-preview/benchmark/run.py --district --fingerprint data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --suburban --fingerprint data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~EmploymentCandidateTests|FullyQualifiedName~TurnPipelineTests|FullyQualifiedName~TurnStorageTests|FullyQualifiedName~MarketStageTests"
```

| Input or result | SHA-256 |
|---|---|
| Synthetic input generator (CandidateBenchmark.cs) | 8DCC739568A307ECB5DBB9C271282539C608A31B310B8DA90BC0550B77C5560C |
| City | 76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664 |
| Library | 35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3 |
| Dense district | C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3 |
| Suburban district | 5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366 |
| Previous Model and Io | 17b99a584bf16842f203a231531641bfc4ba2ddeea7d352c8248bbc0d755d8f2 |
| Indexed Model and Io | 33171e74bf2b123b3c42fb646ab652a09adea6192dea5b374571ea1ec8d7710e |
| Dense outcome | 09F3C6247D24AD0BFC2EDD9DACA647724F27193B685F5B58DCA449B7C25D6C68 |
| Suburban outcome | 1F464909DE2FF31C84826BFABF57455C1FB9F7117D77B1AF3B59C3B53D9D9836 |
