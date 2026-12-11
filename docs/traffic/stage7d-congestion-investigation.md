> Historical evidence. The [LTM10 migration](ltm10-migration.md) supersedes the R0 decision, comparison gates and reproduction commands. Run legacy tools only from the archive branch.

# Stage 7D congestion investigation

**Status:** frozen comparison and city diagnosis completed; controlled city replay and candidate comparison remain incomplete. No production traffic solver was selected.

## Decision and gate status

| Gate | Status | Evidence / remaining work |
|---|---|---|
| P1 — frozen references | Pass | City and compiled-input hashes, link map, manifest, paired noon runs, trace parity, and 339 passing regression tests. NuGet restore required an offline test-runner workaround. |
| P2a — city diagnosis | Pass with scope limits | Seven requested sites and a reproducibly selected control have 10-minute summaries and maps. Three primary links plus the control have aligned 5-second traces, per-step balance checks, and first-difference hypotheses. The traces do not establish which model is behaviorally correct. |
| P2b — causal discrimination | Incomplete | F02/F03 controlled fixtures ran, but no city neighborhood was replayed with crossed boundary offers/supply and no matched one-factor city intervention was completed. |
| P3 — ordering and pockets | Partial | Fixed-geometry F02/F03 checks and G1 pocket tests at 48/96/192 m pass conservation and capacity checks. G1 was run with the existing mixed CTM interference rule only; the strict-FIFO G1 comparison and a full chronological FIFO simulator remain unimplemented. |
| P4a — alternative screen | Incomplete | C4/C8/C16 refinement runs pass hard ledgers on one two-link fixture. M was not run on the same common 1.25 s grid; F is an analytical/test-only allocator, and G/H were not implemented as full run candidates. There is no extracted-site candidate comparison. |
| P4b — shortlist | No shortlist recommended | The evidence is insufficient to advance an alternative or choose a production engine. This gate is not cleared because the candidate comparison is incomplete. |

The investigation supports the existence and location of large CTM–L5 congestion differences, not an error direction. Continue with the unresolved P2b/P3/P4 questions after review; priorities 5–8 remain out of scope.

## Frozen baselines and reproducibility

The working checkout was at `a2b5be7b5c0c63fb79ab5088e8eb78dd56c09c18`. The frozen final Stage 7D baseline is `ed77af743e9295a150163cc73258263c94c4b0c1`; the earlier optimized baseline `3d696be698a96cb00c204c581e6a632529042b79` was retained. The source and test trees at checkout HEAD match the frozen Stage 7D baseline; only reports differ. The investigation edits are diagnostics and fixture support layered on that source. The previously reported CTM buffer correction at `107afef1dd80580c0dfdfc2301d5987464c65b92` is present in the frozen references.

The active save is **Uniform zoning**. `data/city.json` remained unchanged and hashes to `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F`. The manifest also hashes the compiled 1,792-link geometry and static assignment/signal schedule. The city has 208 blocks, 689 graph nodes, 221 junctions, 6,480 tours, 35,210 slots, 64,931 transitions, 218,629.485862 scheduled served vehicles, and 5,892.799806 unserviceable vehicles. Unserviceable mass remains outside the physical ledger.

The retained `.godot/study` reference files provide the four frozen cases: R0, Matched, L5, and L20. New Matched and L5 clean runs started empty at midnight and ended at noon (72 ten-minute bins). A trace-enabled run was compared to its clean run for each model: all eight core series arrays were bit-identical. At noon, Matched recorded 160,136.356621 arrivals, 190,753,764.868 veh·s road time, and 429,545.145 veh·s corrected external wait; L5 recorded 160,146.703593 arrivals, 153,504,270.516 veh·s road time, and 169,266.574 veh·s corrected external wait. Network residuals were −1.86e−7 and −1.88e−7 vehicles respectively. Traces cover 04:00–12:00 at 5 s; retained 144-bin summaries supply the full-day comparison. Waiting uses trapezoidal source-queue endpoint integration, not observed continuous wait.

Manifest: [`manifest.json`](../../.godot/study-7d-investigation-ed77af7/manifest.json). The manifest records the checkout state, compiler/runtime, Release build, machine details, solver grids, tolerances, input and code hashes, and output formats. The verified historical commits are `928e93c245e9c2142064e5d610c7c68300690100`, `107afef1dd80580c0dfdfc2301d5987464c65b92`, `ce30a6ca86e196635a701f96268673c29ba50ec2`, `05961675c7f3f19cb6b023c4ab6af1bc803dc002`, `3ff2402044e3c9090ac02856c4aa9fd1782323e5`, `ffc48328a5a07b217609871d37788e402c914a0e`, `b8f06a58a05ae852bbae8308096a03b878904500`, `e5dc43629a0416615ac032e3c4684661d5b1f122`, and `0bbedfbcaf8ed754ef2f3eba5479e0f981ea3d7f`.

## City diagnosis

The reproducible control rule selected link 1776 from 178 eligible links: among high outbound-demand links with at least 5 vehicles in both runs, minimize the largest 144-bin inventory difference, breaking ties by link ID. Its maximum inventory difference is 0.213 vehicles.

For all rows below, paired values are Matched CTM / L5. “First bin” is the first 10-minute endpoint where the absolute difference exceeds 0.01 vehicles; bin 0 starts at midnight. Road time is full-day link vehicle-seconds from the retained reference series.

| Link | Peak stock (veh) | Stock at 09:00 (veh) | First stock / discharge difference bin | Road time (veh·s) |
|---:|---:|---:|---:|---:|
| 1771 | 98.98 / 7.18 | 93.28 / 6.12 | 45 / 42 | 803,669 / 115,037 |
| 573 | 99.47 / 6.02 | 10.15 / 4.95 | 46 / 36 | 495,671 / 112,512 |
| 1516 | 70.26 / 71.66 | 17.95 / 44.27 | 42 / 30 | 453,805 / 410,149 |
| 636 | 89.66 / 91.64 | 29.45 / 89.26 | 45 / 45 | 422,130 / 915,746 |
| 174 | 13.87 / 47.75 | 5.13 / 41.00 | 45 / 36 | 121,226 / 228,628 |
| 74 | 102.90 / 100.72 | 102.90 / 98.45 | 47 / 47 | 1,047,621 / 849,756 |
| 110 | 80.50 / 81.39 | 76.44 / 77.13 | 36 / 36 | 699,258 / 910,192 |
| Control 1776 | 7.48 / 7.52 | 6.46 / 6.68 | 49 / 36 | 113,762 / 113,762 |

The 5-second trace gives earlier detail than the bin summaries. Link 1771 first differs in post-commit stock during the step beginning 05:06:25 (endpoint 05:06:30) and in discharge during the step beginning 06:01:40; its largest traced stock difference is 97.15 vehicles. Link 636 first differs in stock during the step beginning 05:03:05 (endpoint 05:03:10) and in discharge during the step beginning 06:00:45; its largest stock difference is 87.82. Link 1516 first differs in stock during the step beginning 06:00:45 (endpoint 06:00:50) and in discharge during the step beginning 06:02:05. Its first traced focal movement-request difference is at 06:03:55; a stop-cell-versus-L5-eligible movement-composition distance exceeds 0.1 later, at 07:17:55 (TVD 0.1167). These timings support a local movement-composition hypothesis at 1516, but do not show it initiated the earlier link divergence. The 1771 matched run has a half-storage episode from 08:40 to 10:50; L5 has no half-storage episode there. Link 636 moves in the opposite direction in road time from links 1771 and 573, so the aggregate difference is not uniform across the network.

One-junction directed maps are in [`site-maps`](../../.godot/study-7d-investigation-ed77af7/site-maps/); the index lists endpoint junctions, access nodes, and included links. Link IDs are stable against the frozen input hash; drawing coordinates are graph layout coordinates, not geography, and the maps do not imply lane counts.

**Supported:** the local divergence is real, large, time-varying, and opposite in direction at different sites. **Plausible but unproven:** differing CTM stop-cell versus L5 eligible movement composition contributes at some sites. **Not isolated:** scalar sending/receiving diffusion, signal fallback, receiver/source competition, shared storage, and upstream causes outside the one-junction trace. The control agrees in peak inventory and integrated road time, but its 5-second discharge is not identical.

## Controlled replays and ordering results

The F02 allocation comparison holds two 5-vehicle cohorts until the common 5-vehicle sending budget reopens. The proportional allocation is 2.5/2.5; the strict FIFO grant helper serves 5/0. The existing actual LTM two-batch regression is consistent with the mixed result. For F03, an actual 5 s mixed LTM run with crossed branch service grants zero to A and 2.5 vehicles to open-branch B in [30,35); the strict FIFO helper blocks both because A is the head. All 10 vehicles eventually arrive after the second branch reopens; the residual is 1.78e−15 vehicles. A simultaneous mixed head remains blocked independent of label order in the FIFO helper.

These are controlled mechanism fixtures, not a city-neighborhood extraction. The FIFO helper tests synchronous head grants; it is not the full admission-cohort, delayed-maturity chronological LTM specified in §5.3 of the plan. There is no crossed replay of observed city boundary streams, and no city intervention was run. Therefore these cases distinguish possible mechanisms but cannot attribute the city-wide difference to one of them.

## Pocket and refinement fixtures

The lane-count override exists only to describe explicit test geometries; an empty override preserves the existing two-lane CTM geometry. G1 uses two lanes on the trunk and through branch and one lane in the left pocket. The resulting capacities are 1, 1, and 0.5 veh/s. Storage is:

| Pocket length P | Trunk storage | Through storage | Pocket storage | Path storage total |
|---:|---:|---:|---:|---:|
| 48 m | 94.08 | 13.44 | 6.72 | 114.24 |
| 96 m | 80.64 | 26.88 | 13.44 | 120.96 |
| 192 m | 53.76 | 53.76 | 26.88 | 134.40 |

Each G1 fixture uses a 1.25 s grid and 1,200 offered vehicles. The CTM reaches the specified pocket capacity and fills the upstream trunk to its capacity; peak through-branch stocks remain 0.55, 1.03, and 1.95 vehicles. After service reopens, all fixtures complete 1,200 vehicles within numerical tolerance, with residual magnitudes below 7e−12 and no held external or road mass. The initial left service is an epsilon green to avoid the allocator’s missing-phase fallback; this produces 6.38e−6 vehicles of initial discharge over the first 600 s. This fixture demonstrates finite storage and spillback under the existing mixed CTM rule. It does not compare the same geometry against strict FIFO or establish the analytical backward-wave reopening delay.

The two-link bottleneck refinement run preserved storage at 107.52 and 53.76 vehicles for each candidate and conserved the 1,200-vehicle offer:

| Candidate | Cells/link | Step | Arrivals by 10 min | Road time (veh·s) | Corrected wait (veh·s) | Residual (veh) |
|---|---:|---:|---:|---:|---:|---:|
| C4a | 4 | 5 s | 275.045 | 44,722.40 | 239,613.03 | 4.5e−13 |
| C4b | 4 | 2.5 s | 276.595 | 44,556.00 | 238,904.41 | −4.5e−13 |
| C4c | 4 | 1.25 s | 277.172 | 44,483.59 | 238,647.06 | −6.8e−13 |
| C8b | 8 | 2.5 s | 274.334 | 44,922.68 | 239,810.23 | 0 |
| C8c | 8 | 1.25 s | 275.411 | 44,822.75 | 239,307.64 | 0 |
| C16c | 16 | 1.25 s | 273.776 | 45,033.63 | 240,009.19 | 2.3e−13 |

C8c to C16c changes arrivals by 1.636 vehicles, road time by 210.88 veh·s (0.47% of C8c), and corrected wait by 701.55 veh·s (0.29%). This one-bin screen shows modest refinement sensitivity on this fixture, not convergence or city accuracy. Much of the 1,200 vehicles remains externally held at the ten-minute cutoff, so these runs are not final-drain comparisons.

## Candidate screen, feasibility, and open issues

| Candidate | Result in this investigation | Decision |
|---|---|---|
| Matched C4 | Frozen reference and C4 refinement control | Retain as reference |
| C8 / C16 | Conservation and storage pass on the two-link fixture | Keep as numerical sensitivities; no general convergence claim |
| M — mixed LTM | Frozen reference and F03 mechanism replay | Retain as reference; not shown to be more accurate |
| F — strict FIFO LTM | Analytical grant helper only | Defer full chronological cohort simulator |
| G — movement-separated LTM | Movement-separated analytical grant control only | Defer; no distinct run model screened |
| H — LTM–CTM hybrid | Not implemented | Defer until a discriminating extracted fixture justifies it |
| P — pocket network | G1 geometry in mixed CTM only | Physical storage demonstrated; split-policy comparison remains open |

No clean three-sample runtime or memory screen was made for these candidates. Trace runs are excluded from timing claims. No city runtime is extrapolated from the small fixture. The app builds, and `Main` still calls the same `DynamicDay.Run` production path. No routing, signal schedule, grant rule, return model, UI, cleanup threshold, or production engine choice changed. No independently demonstrated production correctness defect was found, so no mass/service threshold fix was applied.

Unresolved issues carried forward:

- L5 can retain ten tiny positive eligible records totaling approximately 4.24e−8 vehicles at midnight from signal-fallback/request thresholds. This remains a known termination/cleanup issue; it was not “fixed” by deleting mass.
- Source-queue time-step sensitivity, receiver/node semantics under partial-step service, sink service behavior, static movement demand, and the interpretation of speed reporting were not isolated here.
- The city comparison has no real-world traffic observations and no independent ground truth. Lower vehicle-time, closer final arrivals, or higher blocking do not establish realism.
- Return trips, home attribution, invalidation, highway topology, and later production-scale performance work remain out of scope.

## Artifacts and reproduction

Raw, ignored outputs are under `.godot/study-7d-investigation-ed77af7/`: manifest and topology exports at the root, paired 5-second traces and clean series in `replays/`, site maps in `site-maps/`, and fixture JSON in `summary/`. The large compressed 5-second traces are not committed. Key outputs are `summary/site-comparison.json`, `summary/controlled-replay-results.json`, `summary/pocket-results.json`, and `summary/refinement-results.json`.

Commands used:

```powershell
# Required project build; Godot UI was not launched.
& 'C:\Program Files\dotnet\dotnet.exe' build 'C:\Users\alexi\MEGADocuments\Projets\Megablock\Megablock.csproj' --nologo -v q

# Offline test harness build used because NuGet package downloads failed with decryption errors.
dotnet build .godot\study-7d-investigation-ed77af7\localtests\Megablock.LocalTests.csproj -c Release --no-restore --nologo -v q

# Copy the existing test runtime files into the offline harness output, then run all 339 tests.
$out = '.godot\study-7d-investigation-ed77af7\localtests\bin\Release\net8.0'
Copy-Item 'tests\bin\Release\net8.0\Megablock.Tests.deps.json' (Join-Path $out 'Megablock.Tests.deps.json') -Force
Copy-Item 'tests\bin\Release\net8.0\Megablock.Tests.runtimeconfig.json' (Join-Path $out 'Megablock.Tests.runtimeconfig.json') -Force
dotnet vstest (Join-Path $out 'Megablock.Tests.dll') --TestAdapterPath:$out

# Regenerate the summary and schematics from retained inputs and traces.
python tools\traffic\stage7d_investigation.py .godot\study .godot\study-7d-investigation-ed77af7
python tools\traffic\site_maps.py .godot\study-7d-investigation-ed77af7
```

To regenerate a cold/trace pair, set `MEGABLOCK_BENCH=1`, `MEGABLOCK_CASE=Matched` or `L5`, `MEGABLOCK_BINS=72`, `MEGABLOCK_ID=clean-1` or `trace-21`, and `MEGABLOCK_RESULTS` to a new empty replay directory, then run the test filter `FullyQualifiedName~TrafficStudy.ColdRun` once per ID. A `trace-*` ID enables the scoped observer; use a distinct empty output folder because the clean and trace files are created with `CreateNew`. The manifest was generated by setting `MEGABLOCK_INVESTIGATION=1`, `MEGABLOCK_INVESTIGATION_DIR=.godot/study-7d-investigation-ed77af7` and running `FullyQualifiedName~WriteFrozenManifestAndSiteTopology`.
