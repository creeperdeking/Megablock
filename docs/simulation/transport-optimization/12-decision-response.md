# 12 · Do the two grids give players the same advice?

15 December 2026 · [GP-188](../../traffic/validation/scenarios.json) · [Earlier absolute comparison](11-resolution-comparison.md) · [Measurements and changes](12-decision-response.csv)

**The pooled model is unreliable for comparing these edits.** It preserves the dense district's commute ranking of the two edits but reverses the effect of moving jobs relative to doing nothing. In the settled suburban runs it misses almost all the bypass benefit. Keep the 513-market configuration experimental. The most useful next test is to separate the entrances serving a market and retain a cost for reaching the actual highway ramp. Test that change on the settled suburban bypass before varying the market count again.

## Dense district

The ordinary grid has 298 areas and the pooled grid has 15. All six turns reached 30 updates and **remained unsettled**. These changes describe a particular planning horizon. Their stability under further iteration is unknown.

| Change from that grid's baseline | Ordinary bypass | Pooled bypass | Ordinary job move | Pooled job move |
|---|---:|---:|---:|---:|
| Daily commute across the district | −22 s | −229 s | +48 s | −179 s |
| Assigned workers | −197 | +21 | +94 | +21 |
| Assigned within 90 minutes | −197 | +21,429 | +94 | +21,429 |
| Served shopping visits | +8 | −5,170 | −230 | +3,062 |
| Daily commute in the receiving neighbourhood | −46 s | +1,382 s | +1 s | +5 s |
| Employed residents of that neighbourhood | +166 | +3,292 | +501 | −1,326 |

**The bypass beats the job move on district commute times in both grids.** The difference between the alternatives is 70 seconds on the ordinary grid and 50 seconds on the pooled grid. The ordinary grid places doing nothing between them, within 22 seconds of the bypass. The pooled grid predicts both interventions save several minutes. Only the pooled grid gives the job move a meaningful shopping advantage over the bypass.

The bypass attracts estimated work demand in both directions. The ordinary grid puts 45,717 outbound and 69,320 return vehicle-km on it. The pooled grid puts 20,297 and 21,042 vehicle-km on it. Less predicted use coincides with a much larger district time saving. Around the receiving site, the bypass changes the mean from 20.92 to 20.15 minutes on the ordinary grid and from 15.26 to 38.29 on the pooled grid. The latter also changes who gets hired.

Moving 19,593 jobs reverses the sign of the district commute effect. The intended neighbourhood gains essentially no time in either calculation. Its employed residents increase on the ordinary grid and decrease on the pooled grid. That disagreement matters even if total district hiring changes little.

The striking within-budget gain comes from the pooled baseline. It has 21,408 assigned workers over budget on the final review. Both edits bring that figure to zero. On the ordinary grid all three estimates have zero over-budget assignments. Nearly all of the apparent gain is the disappearance of a baseline discrepancy.

## Suburban district

All six turns **settled**. The ordinary grid has 48 areas and took eight updates for every case. The four-market calculation took five updates for the baseline and employment move and six for the bypass.

| Change from that grid's baseline | Ordinary bypass | Pooled bypass | Ordinary job move | Pooled job move |
|---|---:|---:|---:|---:|
| Daily commute across the district | −56 s | −3 s | +2 s | −1 s |
| Daily commute in the receiving neighbourhood | −37 s | −1 s | −31 s | −16 s |
| Estimated daily work vehicle-km on the new road | 44,634 | 0 | — | — |

The ordinary grid predicts a 5.2% saving on the baseline daily commute of 18.04 minutes. Outbound and return demand on the new road total 22,235 and 22,399 vehicle-km respectively. The pooled baseline is already 11.98 minutes and its highway gets no estimated work demand in either direction. A change to a market's estimated access costs can affect the result even if the final work routes do not use the bypass. The ordinary grid prefers the bypass over relocation for district commute time. The pooled grid treats the two as effectively tied.

Moving 1,339 industrial positions has little district-wide effect. The time saving near the receiving site is in the same direction but falls below the review band on the pooled grid. All cases fill approximately 32,873 positions within budget, leave 72,656 workers unmatched, have zero unresolved workers and serve 32,754 visits. Neither grid predicts any blocked roads here.

## What changed

Each resolution gets an unchanged baseline, a bypass alone and a job relocation alone. Compare each edit with **its own grid's baseline**. Use the same LA 2019 crops as GP-187 and the same 170,000 residents-plus-jobs split rule as the 513-market metropolitan run. The cropped districts have their own market counts.

| District | Dense | Suburban |
|---|---|---|
| Blocks, inclusive grid coordinates | x92–107, y118–133 | x168–179, y192–203 |
| Highway | y124.5, x92–105 | y197.5, x168–180 |
| Installed exits along x | 93, 96, 100, 104 | 169, 172, 175, 179 |
| Jobs moved from → to | (100,126) → (98,121) | (174,194) → (170,203) |
| Receiving neighbourhood | x96–99, y120–123 | x168–175, y200–203 |

The [experiment](../../../tools/la-preview/benchmark/AreaWorkDecisions.cs) adds the highway and installs all four exits through the normal editor checks. Estimated work vehicle-km on the new mainline sum directional work requests times link length. This measures planned use. No physical vehicles are loaded.

The relocation exchanges the employment density, zoning, built jobs and active positions of two sites with the same template. The dense exchange includes office, commercial and service jobs, with the corresponding parking and retail effects. The suburban sites are industrial. No homes or residents move in the edit. The harness verifies opening capacity by sector after reconciliation. Normal development follows the estimate.

**Review rule.** Before running the comparison, we expected the highway to attract work in both directions and shorten the district commute. We expected the jobs move to shorten commutes near the receiving site. Treat absolute changes below 30 seconds or 0.5% of the respective baseline count as small. Require the same direction for larger effects. Use these bands for the difference between the two decisions when ranking each outcome separately. No composite score or construction cost is assumed.

Mean daily time and assigned workers within the inclusive 5,400-second budget use the final independent price review. The workers assigned can change. A neighbourhood mean compares its employed residents under each decision, not a panel of identical commuters. Potential access uses the final planning catchment, worker-weighted compatible positions within budget before competition, including parking availability. This is separate from the independent repricing of accepted assignments.

Potential access stayed at 251,305 positions per dense-district worker and 23,483 per suburban worker in every case. No unknown weight was reported. Neither crop tested an expansion of the potential job catchment, so that response remains open. In the dense district, unresolved hiring varied from about 20,976 to 34,395 workers on the ordinary grid and from essentially zero to 21 on the pooled grid. The small total employment changes conceal those differences.

All four unchanged outcomes reproduced the earlier GP-187 fingerprints. The edited city hashes match across resolutions for each decision. Maximum service and storage excesses were below 5e-12 and per-class imbalance below 8e-10. Pending and queued estimates were below 4e-9, with zero held or deferred demand, road offer residuals and forced departures.

## Reproduce

Run serially from the repository root with .NET 8 and Python. The harness copies the LA save and library into temporary benchmark folders. It runs the developing **Fractional + spillback + adaptive routes** method with live shopping, local resets, 16 sweeps before path reconciliation, up to 30 updates and a separate final price check. Each run commits to its disposable in-memory city. No player save or default changes.

```powershell
$city = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json'
$bin = 'tools/la-preview/out/gp188-bin'
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --no-restore -o $bin
foreach ($area in 'district','suburban') {
    foreach ($grid in 'ordinary','mixed') {
        [string[]]$options = if ($grid -eq 'ordinary') { @('--macro=0') } else { @('--macro=8','--macro-split=170000') }
        foreach ($edit in 'baseline','bypass','jobs') {
            $log = "tools/la-preview/out/gp188-$area-$grid-$edit.log"
            dotnet "$bin/Benchmark.dll" "--$area" --fingerprint @options "--intervention=$edit" $city *> $log
            if ($LASTEXITCODE -ne 0) { throw $log }
        }
    }
}
python tools/la-preview/benchmark/decision_response.py
```

Based on a40efef plus working-tree changes. Release .NET 8.0.34 x64, 144 × 600 s intervals, one cold run per case. The CSV includes input and edited-crop hashes, opening stocks, outcomes, local measures, allocations and elapsed seconds. The clock includes snapshot through in-memory commit and diagnostic reads. Loading, edits, fingerprinting and disk history are outside. Local logs stay in `tools/la-preview/out`. Timing is indicative. These isolated crops omit cross-boundary demand and opportunities. Neither grid provides empirical validation or a full-LA intervention forecast.
