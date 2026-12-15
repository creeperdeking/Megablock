# Combined LA routing study · Steps 3 and 6

15 December 2026 · [GP-180](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

## Question

Can the [fixed two-block transfer matrices](03-directional-transfers.md) reduce initial detour search time on a congested LA network while the [joint price and response pass](06-route-updates.md) reduces the cost of updating those routes? Compare the original calculation, each switch alone and both together. The review targets are at least 20% lower combined routing time than the original calculation and 5% lower update time than fixed transfers alone.

Use the live developing fractional hiring turn with spillback, adaptive work routes and shopping feedback. Keep the original cold opening, full shopping access and ordinary work tables. No hierarchical merging or experimental catchment restriction is enabled. Game defaults remain unchanged.

## Result · 47.7% less time for the sampled routing work

The combined implementation took **13.83 s** for one sampled detour construction and one directional update, down from **26.46 s**. That is a 1.91× speedup for those calculations. The comparison uses full-city congestion prices and a subset of destinations. Full LA turn time remains unmeasured.

| Configuration | Detours including setup | Directional update | Combined | Reduction vs original | Managed MB allocated¹ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Original detailed search and separate passes | 18.9134 s | 7.5418 s | 26.4552 s | — | 1,061.1 |
| Step 6 alone | 18.9134 s | 5.4331 s | 24.3465 s | 8.0% | 1,061.1 |
| Step 3 alone | 8.6657 s | 7.2762 s | 15.9419 s | 39.7% | 123.3 |
| **Steps 3 and 6** | **8.6657 s** | **5.1658 s** | **13.8315 s** | **47.7%** | **123.3** |

¹ Mean cumulative managed allocation for the same timed stages. Shared setup, memory-mapped storage and process overhead are outside this figure. The routing study took 357.63 s after input load including graph construction, warmups, all configurations, repeats and audits. It allocated 7,593.2 MB cumulatively and peaked at 2,979.8 MB resident.

Step 3 reduced detour time by 54.2%, including 0.7481 s to compile both peaks. Step 6 then reduced directional update time by 29.0% on those same trees. Both review targets were met. Because the turn reuses detours, only the update saving can recur. Later rounds were not timed on the full map.

### Coverage and correctness

The opening estimate had 210,042 gates with nonzero work delay in at least one direction. The comparison sampled 192 of 5,266 job roots outward and 192 of 5,400 home roots on return. Each search checked all 5,638 possible origins. The update used all active origins in its direction. One detailed search pass settled 47,013,120 directed links. The transfer pass settled 13,714,176 explicit crossings, with additional local compilation, terminal and expansion work.

| Check | Outward | Return |
| --- | ---: | ---: |
| Reachable directed prices | 1,082,304 | 1,082,304 |
| Different paths, same raw price | 7,092 | 10,964 |
| Maximum raw price gap | 0 s | 0 s |
| Legal access changes | 0 | 0 |

Across both directions, 0.83% of reachable legs used different roads. Of 36,864 sampled round trips, 16,044 met the daily budget on the minimum raw detours and 18,390 met it on the smoothed work choices. Every configuration agreed within each check. The maximum absolute difference in smoothed daily cost was zero. Hashes of the directional update outputs matched across all four cases, including route shares and response weights. Equal opening costs do not guarantee that different roads receive the same traffic in later rounds.

## Matched inputs

The [benchmark](../../../tools/la-preview/benchmark/CombinedStudy.cs) separates three measurements. Each process runs under its own 600-second cancellation guard and rebuilds the network from the same isolated city and library. Intermediate binary files stay in the local benchmark output directory. They cannot be applied as a turn or used as game saves.

1. **Opening.** Run the ordinary live market through shopping road admission. Record the ordered work assignments, admitted shopping road requests and unmet and unresolved shopping visits. Store the original double values. Stop before congestion pricing.
2. **Prices.** Restore those inputs on the same initial direct routes. At this point no detours have been chosen. Recompute the work and shopping loads, verify shared work corridor budgets and run the live spillback estimator and signal timing. Save both directional work delays per road and movement. For the district check, compare every restored price against the corresponding value in an uninterrupted solve.
3. **Routing.** Hold those prices fixed for all four configurations. Select evenly spaced indices from the active home and job lists independently. Check every possible origin for each measured detour. The intersection of the root lists supplies both directions for the daily budget check. This includes destinations that received no assignment.

The cold turn chooses detours at raw prices, then blends the raw delays at the live opening weight of 0.25 for the expected prices. Equal-cost paths under raw congestion can have different free-flow costs, turn delays and response weights. Check the raw minimum separately from the smoothed daily commute using the normal route split limit, direct and detour shares, access and parking. Count any eligibility changes, including at the inclusive 5,400-second boundary.

## Timing and checks

* Search times average two full sample passes in each direction. Reverse which search runs first by destination and pass. Charge the full matrix compilation for both directions to each sample. Include expansion onto the original roads and turns.
* Update times use the production directional work calculation on the selected trees and **all active origins**. Reset shares and response history for each trial, warm each case once and rotate the four configurations through all four timing positions. Include setting response weights, pricing direct and detour paths and updating shares. Compare hashes of the two prices, response, share, ratio and published directional time on each tree set. Exclude the resets, validation and hashing.
* The combined timing adds one search and one update for the same roots. Repeated timings measure the same opening inputs. They do not represent later congestion rounds. Graph preparation, the initial market, pricing pressure, full accessibility tables, reading past shares, reconciling both directions and further market feedback are outside the timed comparison.
* The bridge test compares separate and joint response on identical transfer paths across an infrastructure edit. The live district replay validates the checkpoint mechanism and the resulting independent final review. The metropolitan sample cannot establish later employment allocation, shopping, settlement or full-turn runtime.

## LA opening demand

The 2019 input contains 12,726 blocks, 5,638 economic areas, 47,962 graph nodes and 122,490 directed links. The opening market reached 4,444,298.514 assigned workers, 170,312.769 unmatched and 3,712,169.440 unresolved. These numbers precede the first congestion update. They do not describe settled employment. The retail plan served 2,796,148.453 daily visits and left 2,199,919.980 unmet, including 6,860.460 denied by road capacity. Each routing configuration starts from the same demand.

The first spillback estimate flagged 829 blocked roads. Pending demand was 1.354 × 10⁻⁶ vehicle-equivalents, all queued, with 1.346 × 10⁻⁶ reported rounding. Held demand, deferred demand and residual offers were zero. This is a planning estimate. No physical journeys were loaded and no independent empirical accuracy was measured.

### Time outside the routing comparison

The opening market took **436.55 seconds** after loading. The first pressure calculation in the replay took **300.36 seconds**, including 104.27 seconds for loading and verification and 196.09 seconds for spillback and signal calculations. Together those two measured stages alone took about **12 minutes 17 seconds**. This sum excludes writing the checkpoint and rebuilding the network in the other process. It is a cross-run comparison, subject to machine load. Neither route optimisation touches those two stages.

Including diagnostic work, the opening process took 440.56 seconds after loading, allocated 21,793.7 MB cumulatively and peaked at 5,852.8 MB resident. The price process took 446.70 seconds, allocated 8,187.4 MB and peaked at 4,477.5 MB. Do not add process totals to estimate a turn. A benchmark build overlapped part of the opening and selected tests overlapped network preparation in the price process.

## Live district validation

The replay reproduced all 3,738 suburban and 9,336 dense directional delay pairs exactly against uninterrupted live pricing. In each preview the combined routing switches then drove the actual market and independent review. Both outcomes matched the earlier [step 3 experimental fingerprints](03-directional-transfers.md#sha-256-records). Those outcomes differ from detailed routing at floating-point precision. Each district had one combined preview. Its elapsed time includes the checkpoint audit and all four routing cases, so it is unsuitable as a speed comparison.

| Final estimate | Suburban | Dense |
| --- | ---: | ---: |
| Feedback updates | 8, settled | 30, unsettled |
| Assigned workers | 32,872.893 | 399,649.504 |
| Unmatched / unresolved | 72,655.948 / 0 | 33,026.019 / 21,150.200 |
| Mean daily commute, seconds | 1,082.555 | 1,333.324 |
| Served / unmet visits | 32,754.181 / 30,563.124 | 158,390.334 / 113,905.100 |
| Preview including audits | 4.06 s | 68.45 s |
| Cumulative managed MB / peak resident MB | 257.9 / 238.0 | 4,958.9 / 721.3 |

Both districts had zero departures, zero above-budget assignments, zero deferred offers, zero held demand and zero metering residual at review. All pending demand was queued, below 5 × 10⁻⁹ vehicle-equivalents in each district. The dense district flagged 58 blocked roads at review.

## Decision

Keep the combination available for future benchmarking. It met both routing targets and preserved the measured opening prices and classifications. The next performance investigation should separate the 196-second spillback and signal calculation from the 104-second demand build and verification. Both recur as the market changes. Preserve work and shopping capacity checks when testing any reuse.

## Reproduce

From the project root, run these commands separately. The three LA stages use the checkpoint written by their predecessor. Verify that the reported hashes match. Recreate both inputs after changing the city, library, simulation settings or model.

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~RouteChangeTests|FullyQualifiedName~DirectionalTransferTests"
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --nologo -v q
$dll = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
dotnet $dll --preview --suburban --fingerprint --la-routing-verify $city
dotnet $dll --preview --district --fingerprint --la-routing-verify $city
dotnet $dll --preview --la-routing-opening $city
dotnet $dll --preview --la-routing-prices $city
dotnet $dll --preview --la-routing-sample $city
```

For a combined preview without comparison or checkpoint overhead, use `--preview --transfer-work --joint-response`. Add `--district --fingerprint` or `--suburban --fingerprint` to compare district outcomes. The ten-minute guard remains in effect.

All 105 selected live and analytical checks passed, including [the combined bridge edit](../../../tests/RouteChangeTests.cs), the earlier routing and shopping scenarios, supply and storage checks and the validation registry. Local runs used .NET 8.0.34 X64 Release, one solver thread and 144 intervals of 600 seconds. The LA city, library and district inputs match the [step 3 SHA-256 records](03-directional-transfers.md#sha-256-records). The capture build wrote the opening while the benchmark reader and sample were added. Model and IO sources stayed identical.

| SHA-256 record | Digest |
| --- | --- |
| Model and IO | `c2812be44daa45b46b7ddc67101a569710a30d5a877f32b3d583212598ceb1e7` |
| Opening capture DLL | `2EF6AA618906054FB04F76C26F10881402FBC8EFB39E413664AFAB6E8E342536` |
| Replay and comparison DLL | `77C63F81307B80C457CD56DF18B584A25463136276DEAAE5B068135AC7F7C691` |
| LA opening demand | `8818AB6A0F34B3A922572F78804B37E9EEF006E5F337693E56B6D0A57245D9C2` |
| LA directional prices | `B06925509A6789506A12637A01B40C61DC65E93EF525A8741BD32EB828443261` |
| Sample outward state, all methods | `5D2B5826CE5D8E8CDA58A94E5C5D0480BE8C315D82D367AD856C58995ADED045` |
| Sample return state, all methods | `0AF325F4C9E030FABF4BB93F6F9737498406E83B24EC8BB3205838698C610466` |
