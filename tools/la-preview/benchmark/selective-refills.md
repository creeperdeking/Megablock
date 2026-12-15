# GP-167 · Selective road-capacity refills

The developing fractional spillback turn still clears five qualification tiers against shared directional service. It still allows one simultaneous retry per tier after releasing rejected offers. Reducing the number of retries could leave workers unmatched who would have found another opening. This change reduces work inside each large refill and preserves all opportunities to bid.

## What can be reused

1. Index the requested slots by workplace for the morning and by home for the evening. Read the direct and detour shares once per request in each direction. Accumulate the two branches separately, skipping unused detours. Publish the direct tree first.
2. Record the ordered additions to road loads for each destination. Compute the joint grant for every road on the frozen requests. If all roads touched by a destination have a full grant, every active branch there permits the entire request in that direction. Skip the grant calculation for that destination. A constraint in the other direction still applies.
3. If any grant cuts a pair, mark both its workplace and its home for reloading. Recalculate both trees from the accepted quantities even if only one direction caused the cut. For unchanged destinations, replay their recorded additions in the original order. This avoids changing the rounding of totals shared with affected trees.
4. Release individual slots in order, update both peaks and recheck availability. Discard all recorded contributions before indexing another batch. Never reuse a grant across tiers, retries, route changes or feedback rounds.

Each direction stores at most 1,048,576 road contributions (16 MiB of payload). A missing or incomplete record falls back to full grant and reload calculations for that destination. The same applies if a positive route share has no representable load. Small batches retain their direct path walks. The unchanged joint service audit still checks the reloaded assignment.

## Paired check on real requests

The [GP-166 dense district](live-contracts.md) generated 4,631,790 refill requests in 283 batches, including 128 retry batches. The audit covered all 4,393,996 requests in the 251 batches large enough for tree sweeps. Of these batches, 191 were constrained. The other 32 small batches in the turn used the unchanged path calculation.

The audit compared both implementations once per large batch, alternating order. All requested road loads, per-slot grant ratios and accepted loads matched exactly. Both arms use the combined traversal of direct and alternate branches. The control disables load recording to force a full grant and reload sweep. Aggregate time fell from 4.5529 s to 3.9543 s, **13.1% less time** for this part of the calculation. This includes indexing, computing requests and, where needed, granting and reloading. It excludes the common limit calculation, result comparisons, wage releases, publishing availability and other turn work. The memory and time totals of the instrumented run include the audit itself.

## Live district result

The profiled run reduced directional home/workplace grant evaluations from 6,389,108 to 2,699,651 (57.7%). It skipped 3,942,059 slot legs in grant calculation, replayed unchanged loads covering 1,741,724 slot legs and avoided 1,041 unused detour sweeps. Several slots can share a pair. The two leg counts can overlap. The number of auctions and retry batches stayed the same.

| Profiled work | GP-166 | GP-167 |
|---|---:|---:|
| Refill requests | 1.950 s | 2.349 s |
| Refill limits | 0.036 s | 0.042 s |
| Grants, reload and commit | 3.446 s | 2.680 s |
| Retention | 4.243 s | 4.760 s |
| Reservation pay | 2.662 s | 3.071 s |
| Cumulative managed allocations | 4,856 MB | 4,873 MB |
| Peak process working set | 681 MB | 711 MB |
| Whole turn | 42.19 s | 47.75 s |

Recording contributions costs memory and time. The paired comparison supports using selective refills on the measured workload. There is no evidence of an overall turn speedup from this single pair. Unrelated stages varied. A more heavily constrained network may offer less reuse. Full LA turn runtime remains unmeasured.

The outcome hash matched GP-166 in both runs. The district remained unsettled after 30 updates. All 399,649.50 hires were below 90 minutes at review. There were 33,026.02 unmatched and 21,150.20 unresolved workers, 63,377.16 vacancies and 113,905.10 unmet visits. Queued and outstanding estimates stayed below 5e-9, with zero held, deferred and residual road offers. These are planning estimates. Physical stranded stock and empirical validation are unmeasured.

Working tree based on `a40efef`, .NET 8.0.34 x64 Release. One cold synchronous profiled turn and one separate audit. Both use the [GP-165 inputs and hashes](contracts.md), 253 placements, 298 simulation areas, 144 daily bins of 600 seconds. Overall timing includes snapshot through in-memory commit and excludes compilation, loading, hashing, UI and history writes. Peak process memory includes load. Model and Io SHA-256 `f4655d021b37971653f36d424d452a3fe71e590a07ee84891351b5fe41559267`. Outcome SHA-256 `0689DF3033B7F49E5BB81B9662830B06B04270AB652E7B9DD3D69925E1C3345B`. Local logs are `tools/la-preview/out/contracts/{audit,selective,selective-tests}.log`.

## Reproduce

From the project root, run separately with .NET 8 Release. The audit disables the ordinary profiler. It alternates which implementation runs first and checks requested loads, individual grants and accepted loads on the same live inputs before the game commits the refill. It adds extra calculations to the turn, so use the separate profiled run for overall timing.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
python tools/la-preview/benchmark/run.py --district --fingerprint --audit-refills $city
python tools/la-preview/benchmark/run.py --district --fingerprint $city
$env:MEGABLOCK_BENCH = "1"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~SharedRouteTests|FullyQualifiedName~CompactBidTests|FullyQualifiedName~SimulationBoundaryTests|FullyQualifiedName~ContractStudyTests.LiveBridge|FullyQualifiedName~TrafficRegistryTests"
```
