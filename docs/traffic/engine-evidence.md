> Historical evidence. The [LTM10 migration](ltm10-migration.md) supersedes the R0 decision, comparison gates and reproduction commands. Run legacy tools only from the archive branch.

# Stage 7D.5 evidence and reproduction

## Experiment design

The reference is the outbound Uniform zoning save with SHA-256 `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F`. The [previous investigation](stage7d-congestion-investigation.md) records the inputs and prior fixtures. The focused run supersedes its decision status. The historical [city measurements](../../thinking%20about%20cities/traffic%20stage%207B-7C-7D.md) supply the timing samples. All runs start empty at midnight. The city has 208 blocks and 1,792 links. The served schedule totals 218,629.486 vehicles and excludes 5,892.800 unserviceable trips.

* At signal 142 retain 143, 643, 1238 and 1770 inbound and 142, 642, 1239 and 1771 outbound. Exit supplies are 141, 641, 1242 and 1768. The [1771 map](../../.godot/study-7d-investigation-ed77af7/site-maps/site-1771.svg) also shows the exterior continuation.
* At signal 46 retain 47, 637, 1230 and 1232 inbound and 46, 636, 1231 and 1233 outbound. Exit supplies are 45, 635, 1236 and 1282. See the [636 map](../../.godot/study-7d-investigation-ed77af7/site-maps/site-636.svg).
* All eight roads in each fixture remain dynamic. The four perimeter access nodes cut the graph before the next signals. Each outside road or access competitor supplies a per-step post-service request. A refusal stays outside. Local offers accumulate in persistent queues and compete for the same receiving budget. The node applies internal greens, fallback and receiver scaling once. Only accepted arrivals enter the frozen transition split. Exits leave the fixture ledger separately from destination completions. Outside feedback remains conditional on the original city.
* The two gzip tapes contain one header and 8,640 frames each. Each frame holds pre-competition exit supply, end stocks, held local queues and staged requests including keys and realized grants. Actual grants serve only as comparison targets. The original trace-21 CTM budget fields were read after reset and must **not** be used for supply. The new observer snapshots them before allocation. The initial replay also omitted the CTM queue cutoff, first visible at step 7958 at site 636. Restoring the existing cleanup ledger removed that error without a tolerance change.
* The adapter uses the original compiled city transitions, cell sending and receiving, LTM histories, maturity calendar and urban allocator. It independently advances local CTM slots. The inverse-order allocator control replays the city's internal pre-signal vector against replay supplies and outside provisional competitors. Local access waiting integrates held endpoints by trapezoid. A vehicle can request service repeatedly. Denied attempt sums do not measure unique vehicles.
* For each focal link, the five-second rows contain post-step stock, discharge, admission, summed local queue, focal vehicle-seconds, focal external request, available supply, competing request and focal external grant. The byRoad summaries cover all eight roads. Episode pairs give first and last qualifying sample times in seconds. Fine runs integrate four uniform portions of each original interval, then report at five-second endpoints. These interpolated inputs cannot recover unknown within-step ordering.

## Native verification and crossed experiments

Gates A and B passed. Both full-city captures matched all eight clean arrays and the residual exactly. Across four native replays the largest absolute discrepancy over stocks, queues and keyed grants was 8.19e−12 vehicles. L1 sums for 1771 A/D were 1.2e−10 and 2.1e−8, and for 636 A/D were 2.7e−10 and 2.1e−8. Reversing allocator order produced at most 7.63e−13 error. Maximum absolute end residual across all cases was 2.54e−8, maximum bin-end key imbalance 4.12e−11 and maximum recorded cleanup 2.30e−5 vehicles. See [native checks](../../.godot/focused-7d/native-replay-checks.json).

Gate C passed for conditional contrasts. A/B use CTM boundaries, C/D use LTM boundaries. A/C propagate with C4 and B/D with mixed L5. Each row below gives focal vehicle-seconds from midnight to noon, then 09:00–12:00 only.

| Site | A | B | C | D |
|---|---:|---:|---:|---:|
| [1771](../../.godot/focused-7d/1771.svg) | 781673 / 648270 | 754899 / 626889 | 92078 / 30459 | 93041 / 29984 |
| [636](../../.godot/focused-7d/636.svg) | 402977 / 46128 | 514728 / 108178 | 897993 / 496382 | 896594 / 495060 |

For 1771 the solver contrasts B−A and D−C are −26,773 and +964 veh·s. Boundary contrasts C−A and D−B are −689,595 and −661,858, with interaction +27,737. For 636 the same contrasts are +111,750 and −1,399, then +495,016 and +381,867, with interaction −113,150. See [all metrics](../../.godot/focused-7d/crossed-replay-metrics.json). Exterior requests can include repeated attempts. Different accepted mass across crossed runs is therefore possible.

First A/D endpoint gaps above 0.01 vehicles occur at 05:06:30 and 05:03:10 in stock on 1771 and 636 respectively. Both first exceed that threshold in admissions at 06:00:25. The focal exit request and grant differ at 07:01:45 and 06:00:50, downstream supply at 08:19:40 and 07:41:45, and local queues at 07:26:05 and 08:11:15. Small differences accumulate before a per-step threshold is crossed. Both focal roads end at unsignalized accesses. Their group totals alone cannot identify cohort order. The earlier agreement control 1776 had a maximum bin-end gap of 0.213 vehicles.

For both sites the evidence supports amplification by receiver and storage feedback. Identical-vector replay weakens the node-policy and grant-defect hypotheses. Scalar discretization can contribute to early low-flow offsets. Ordering changes bypass in the fork, but remains inconclusive as the origin of the city gap. The outside network generated the tapes and its own initiating cause remains unresolved.

## Refinement and intervention

Gate D passed as a comparison. With the preselected congested tapes, focal road times for C4, C8, C16 and M at 1.25 s are 781568, 788223, 792498, 752798 at 1771 and 898012, 893019, 885298, 896343 at 636. C8 to C16 changes focal time by 0.54% and −0.86%, with focal departures changing by −8.98 and −0.85 vehicles. Half-storage episode endpoints move by at most 65 s. The eight-road time changes by −0.72% and −0.31%. At 636 the focal refinement increments grow in magnitude and adjacent links still disagree with M. General convergence is unresolved. The local queue integral under M drops from 4726 to 1181 and 6548 to 1636 veh·s when h falls from 5 to 1.25 s. This sensitivity applies even when focal peaks barely move. See [refinement](../../.godot/focused-7d/refinement-metrics.json).

Gate E passed the direction and reversal checks. The experiment adds 0.2 veh/s of downstream receiving opportunity capped at 1 veh/s, preserving all other competitors and routes. The expectation was higher focal throughput when supply binds. On 1771 with CTM tape, receiver 641 restricted C4/M for 1820/1840 steps. Both drop to zero binding steps. Peaks fall from 99.16/98.92 to 7.24/7.26, and fixture egress increases by 306/196 vehicles. On 636 with LTM tape, receiver 1236 restricts 2046/2041 steps, falling to 161/185. Peaks fall from 90.89/91.77 to 15.55/14.63 and egress rises by 337/408. C4 local wait rises 64 veh·s at 636 while M wait falls 452. Admitting more exterior traffic can move competition upstream. The imposed exterior supply cannot predict later downstream congestion. All four cold restorations match every baseline row exactly. See [interventions](../../.godot/focused-7d/interventions.json).

Gate F stops without an extra ordering model. Gate G rejects the faster steps for local sensitivity. Gate H selects provisional R0 in the [decision record](engine-decision.md). The game build produced zero warnings and errors. The offline Release suite passed 344/344, with opt-in captures and the paired replay run separately.

## Controls and screening

The existing scalar suite covers pulse delay, bottleneck cumulatives, closure, backward-wave recovery, service overlap and long links. Urban tests cover independent destinations, a locked ring, shared sources, short sections, fallback and tiny demand. F02 and F03 retain the analytical chronological comparator. The mixed model can serve 2.5 younger vehicles while the older branch is blocked at 5 s. The three G1 pocket tests retain their explicit additional storage and epsilon-green limitation. No dedicated pocket is inferred in the saved city.

The new fork has 300 vehicles per branch plus 480 competing access trips over 600 s. The blocked branch receives no completions. In the first 600 s the trunk discharges 26.86, 13.44, 6.72 and 87.08 vehicles for C4, C8, C16 and M at 1.25 s. CTM localizes mixing to a shrinking final cell. M mixes across all mature vehicles. Both respect shared storage. With the branch open at 0.4 or 0.6 veh/s all 1,080 complete within 2,400 s. The access competition limits the benefit of the higher branch capacity.

At 0.4 veh/s the M trunk discharges 271.25, 288.75, 307.74 and 336.95 vehicles by 600 s at 1.25, 5, 10 and 20 s respectively. L10 and L20 differ from L5 by 6.6% and 16.7%. Total time falls from 180,233 veh·s to 172,144 and 160,244, respectively. Neither faster step clears the local flow screen.

The [city step screen](../../.godot/focused-7d/step-screen.json) uses every road, including minor links. L10 and L20 change full-day combined time by −0.32% and −0.92%, with all-link discharge L1 ratios 0.095% and 0.276%. The historical major-flow ratios are 0.125% and 0.364%. The 09:00 arrival differences are +61.88 and +175.47. Final differences are below 0.000001 vehicles. No matched half-storage crossing shifts over one bin, with one unmatched crossing at L20. External waiting increases 94.71% and 269.68%, or 0.73 and 2.09 s per served trip. The all-road peak screen flags one and nineteen links respectively. At L20 links 121, 1050 and 1276 exceed both local queue triggers at bin endpoints. Link 1276 rises from 3.58 to 13.79 vehicles. These are aggregate link samples and cannot exclude shorter individual access delays.

## Reproduction

Run from the checkout with Python 3.11+ and .NET 8. Keep the prior clean 72-bin series and frozen study in place. Archive previous focused outputs before regenerating them. The scoped capture and replay tests are opt-in. The normal invocation is below.

```powershell
dotnet build Megablock.csproj --nologo -v q
dotnet test tests/Megablock.Tests.csproj -c Release
foreach ($model in 'Matched','L5') {
    $env:CAPTURE7D=$model
    dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~CaptureFocused
    if ($LASTEXITCODE) { throw 'Capture failed' }
}
Remove-Item Env:CAPTURE7D
$env:FOCUS7D='1'
dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~FocusedTraffic
if ($LASTEXITCODE) { throw 'Replay failed' }
Remove-Item Env:FOCUS7D
python tools/traffic/focused_decision.py
```

This checkout used the [offline harness](stage7d-congestion-investigation.md#artifacts-and-reproduction) because NuGet restore had failed. For the final replay build use the same local project with `-o .godot/study-7d-investigation-ed77af7/rerun`, copy the two runtime JSON files there, and use that output directory for VSTest. The opt-in filters map to `--TestCaseFilter:FullyQualifiedName~CaptureFocused` and `--TestCaseFilter:FullyQualifiedName~FocusedReplay`. The [focused directory](../../.godot/focused-7d/) contains ignored tapes, case rows, overlays, checksums and machine-readable metrics. The 144-bin reference series remain in [.godot/study](../../.godot/study/).
