# Los Angeles routing and work network initialization

14 December 2026 · [Reproduce](README.md) · [Previous benchmark](shopping.md)

## Why combine the stages?

In the earlier opening the first stage counted every equal shortest path and wrote a compact policy for each destination. Work network initialization then reread the policies, reconstructed the same counts and probabilities and chose a single direct work route at each junction and origin. This repeated a sweep over nearly the entire network for each of 12,726 destinations.

On large developing turns [AccessRoutes](../../../src/Model/AccessRoutes.cs) now chooses the direct work branch while counting shortest suffixes. It uses the original hash of node and destination, original candidate order and original division and subtraction order for the probability draw. It traces only branches accessible from gate entries and stores them in the existing distance sweep order. The full policy still includes all tied choices for shopping, including choices that work trips do not take. Costs are computed for all sites, including empty ones.

The immutable direct trees belong to the compiled routes. [WorkDirection](../../../src/Model/WorkDirection.cs) reuses the same tree for both peaks. Detours, offers and history remain separate. The existing network key governs reuse. A previously empty site can acquire residents or jobs without changing that key. Such destinations build their trees on demand from the full policy, as do small maps. A new graph or changed network key still triggers compilation.

[DestinationSearch](../../../src/Model/DestinationSearch.cs) tracks the queue bin of each pending node and a candidate outgoing link. Every open link is relaxed at its final suffix cost. An improvement larger than the tie tolerance rules out all earlier candidates, and any subsequent candidate within the window cancels the shortcut. Ambiguity, including a small improvement from the same road, falls back to checking the outgoing roads in their original order. Non-decreasing suffixes cannot take the shortcut. The 16-second bins still affect queue order only. Distances, the 0.0001-second tie window and the inclusive 5,400-second daily work budget are unchanged.

## Full opening

Both runs use the same graph with 47,273 nodes, 120,674 links and 12,726 blocks. Compare **the sum** of compilation and work setup since the direct trees now build during compilation. The intervals exclude the intervening parking and employment calculations.

| Interval | Previous | Combined construction |
|---|---:|---:|
| Routing, including policy writing | 226.88 s | 241.49 s |
| Remaining work network setup | 118.81 s | 0.16 s |
| Combined | 345.69 s | 241.65 s |

The measured reduction was about 104 seconds (30%). The [earlier employment run](employment.md) took 290.99 seconds for these stages, so machine conditions matter. The new nested measurements were search 50.52 s, sorting 65.73 s, resolving choices 65.47 s, access gates and travel tables 17.86 s, packing 2.62 s and finishing the sampled work trees 39.16 s. The last measurement excludes choosing branches during the earlier sweeps. The new measurements do not isolate the effect of the unique-link shortcut.

The packed policy size remained 1,473,199,300 bytes. Building trees earlier increased the process working set at the routing checkpoint from 1,519 MB to 4,489 MB. This includes file-backed pages. At the end of network setup the working sets were 4,648 MB and 3,919 MB respectively. The free-flow and parking-adjusted employment counts remained 260,996,682 and 254,437,720 proposals, followed by 118,754,451 shopping proposals. Equal counts alone do not prove every metropolitan assignment is identical.

**The full turn remains above 600 seconds.** Market setup finished at 443.84 s and the benchmark stopped at 600.12 s during wage-based employment, before a congestion price. It reached 747,093,067 allocation proposals in 51 passes. Completed hiring intervals took 93.73 s with another 37.51 s in an unfinished stage. The first priced tier alone generated 56,090,624 first-pass proposals and 43,816,242 on its second pass. This makes repeated wage bids, exchanges and road constraints the next profiling candidates. The whole run allocated 19,386.6 MB cumulatively and peaked at 7,024.8 MB process working set. Timing, memory and proposal counts at cancellation cover different amounts of work across versions.

Full LA employment, unserved shopping, estimated queues, held, outstanding, deferred and residual demand and convergence remain unknown. These are planning estimates. No physical journeys were loaded. Independent empirical accuracy is unmeasured.

## Verification

The .NET build had no warnings or errors. All 50 selected tests passed. [RouteCompilationTests](../../../tests/RouteCompilationTests.cs) compares unique links with an independent outgoing scan at directed shortest-path distances. It covers near ties on both sides of the tolerance, closures, a same-bin improvement, stale entries and an island. A second fixture compares directly compiled and decoded trees on every origin and destination, including ties with unequal suffix counts, a newly active site and a site without access. It requires identical path links and movements, entry links, costs, load propagation and tree reuse across directions. [TurnStorageTests](../../../tests/TurnStorageTests.cs) compares the same live developing turn with managed storage and forced packed storage, exercising both construction paths.

A separate local 25-block reference comparison with revision `5faef4912e85df0528e9818e1d89de64b2d7df0a` matched both the first turn with eight updates and the next with prior prices and seven updates. [Fingerprints](../../../tests/OutcomeFingerprint.cs) cover city state, development, hiring, shopping and directed costs, excluding elapsed time and the parameter record. Free-flow employment and both opportunity catchments also matched.

The 253-block district completed in 90.65 s versus 91.01 s previously. This small map uses managed policies. It is an outcome check and does not measure large-map tree fusion. Both runs reached 2021 after 30 updates and 31 prices, still unsettled. They matched at 1,148 allocation passes, 39,019,384 proposals, 114,029.67519235704 unmet shopping visits, 1.8354653798366481 × 10⁻⁹ estimated vehicles queued and outstanding, zero held, zero residual offers and zero deferred gate demand. The audit checked 64,009 parking pairs and found 60,467 highest-tier offers both before and after parking. Processing road bids and loads remained the largest interval at 40.96 seconds. Managed allocations were 5,118 MB cumulatively and peak working set was 629 MB.

## Reproduction

One fresh .NET 8.0.34 Release process per city case, fractional hiring with spillback and adaptive routes, live development, shopping feedback, paused demography and 144 ten-minute bins. The full command uses `--ten-minutes`. The district uses `--district --audit-opening`. The timer covers snapshot creation through in-memory commit or cancellation. Build, loading, UI, archiving and persistent saves are excluded. The earlier full run overlapped test compilation during routing. Paging and machine load varied. No extrapolation from the district or claim of empirical accuracy is intended.

| SHA256 | Value |
|---|---|
| City | `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Clipped district | `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D` |
| Model and IO before | `ccfc565d39acc38894fd3f80130680074ac8fd9575113d14e19a52ad4ee13b09` |
| Model and IO after | `d49dcbb6a7f87551ad75e14d522d74a9086b8b61d7d58b13560e9af622b6bcf9` |

The runner hashes source files before injecting timing probes. Local logs in `tools/la-preview/out` include `routing-full.log`, `routing-district.log`, `route-tests.log`, `shopping-full.log` and `shopping-district.log`.
