# Reference cities · Phase 10C

> The metropolitan results below used earlier methods. See the [current bridge comparison](decision-stability.md). Reproducing an older method requires prior agreement and the additional environment setting `MEGABLOCK_HISTORICAL=1`.

[Handbook](../README.md) · [Test contracts](../../traffic/validation/scenarios.json) · [Fixture builder](../../../tests/ReferenceCities.cs) · [Metropolitan tests](../../../tests/ReferenceCityTests.cs)

**What changes when the player changes one thing?** Start with a town where the mechanism is easy to isolate. Then check whether the result survives competition for jobs, shops and road capacity at ten million residents. The first large run already found a reversal. A new interchange enabled workers to cross a gap in the small town. The large city gained access on paper but assigned no commuters across the same kind of connection under Adaptive routes.

## Ten small comparisons

[NeighbourhoodTests](../../../tests/NeighbourhoodTests.cs) runs the developing turn with Fractional + spillback + adaptive routes. The divided town also runs both metropolitan policies. Each arm starts from a fresh 2020 opening. All ten hypotheses passed on the first run. Each turn also checks population, positions, workforce, shopping demand and analytical service.

| Test | Change one thing | What would support the hypothesis? |
| --- | --- | --- |
| GP-115 Divided town | Open the second highway interchange | Workers reach jobs and disconnection departures stop |
| GP-116 Commuter corridor | Bring 500 office jobs closer | Reviewed commute falls without losing hires |
| GP-117 Second centre | Shift half the offices to the eastern end | Eastern residents find local jobs and their mean hiring time falls |
| GP-118 Scarce jobs | Expand an employer from 100 to 300 positions | Fewer workers go unmatched. Scarcity alone causes no access departures |
| GP-119 Skilled district | Train the workforce for the available jobs | Hiring becomes possible. A skill mismatch alone causes no access departures |
| GP-120 Parking desert | Restore parking in a connected town | Jobs can be filled. Missing parking alone causes no access departures |
| GP-121 Village shops | Add a shop where there were none | More visits served and fewer unmet |
| GP-122 Retirement district | Add nearby retail | Less waiting after two years and fewer retiree departures after four |
| GP-123 Zoned extension | Permit 500 unbuilt office positions | Some open at close without affecting current hiring |
| GP-124 Overbuilt suburb | Build an empty extension instead of leaving it zoned | No removals at the first close. Surplus homes disappear at the second |

## Three metropolitan layouts

GP-125 builds and verifies the openings without solving a turn. Each has 2,000 blocks of 768 m per side. The same 1,000 residential sites hold 10 million people in four million built dwellings. The dwelling mix is 40% compact, 35% standard and 25% family. Two hundred retail sites supply two million positions. Two hundred office sites supply three million. Six hundred blank blocks complete the boulevard grid. These are aggregate templates for experiments, held in memory. Running them never opens or changes a player save.

* **One centre** places the offices nearest the middle of a 50 × 40 grid.
* **Four centres** places 50 office sites around each quadrant centre. Only the location of offices changes. The fringe is the northernmost and southernmost five rows, with 2.5 million opening residents.
* **Divided city** moves all offices east and leaves two columns of empty land between two 25 × 40 banks. A highway spans the gap. The baseline has a western interchange. The intervention adds just the eastern interchange. The city has 2,000 placed blocks in both arms. Compare the banks within this pair only.

[The follow-up experiment](shopping-feedback.md) reruns these openings with updated shopping times, road admission and delay recovery. The results below preserve the original comparison.

## First metropolitan experiment

GP-126 advances each opening once from 2020 to 2022 using **Adaptive routes**, up to five rounds. GP-127 repeats the connected opening and changes the numerical policy to **Queued capacity + adaptive routes**. These are statistical estimates. Every GP-126 solve reached the cap unsettled. Read magnitudes as evidence about this configuration. No target is used to tune a commute or force a city to grow.

| Opening | Hired | Unmatched | Reviewed daily mean | Above 90 min | Unserved visits | Wall time |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| One centre | 4,078,112 | 864,743 | 54.3 min | 669,765 | <0.01 | 76.2 s |
| Four centres | 4,621,330 | 321,524 | 48.2 min | 36,626 | <0.01 | 101.6 s |
| Divided | 3,471,427 | 1,471,427 | 44.3 min | 36,880 | 300,952 | 36.8 s |
| Connected | 3,471,427 | 1,471,427 | 42.6 min | 9,442 | <0.01 | 75.3 s |

Employment counts refer to the assignment. The independent review reprices those same workers after hiring. Eligibility at hiring uses the inclusive 5,400-second round trip. A shorter mean among those still employed can coexist with serious exclusion. All four openings had 4,942,854 workers after ageing, fewer than 0.01 unresolved workers, no arrivals or exits and 9,970,487 closing residents. These full-stock designs isolate location effects over a single turn. They give little evidence about long-term growth.

### Moving the same offices

**The fringe gained access.** Jobs within a 30-minute free-flow round trip rose from 520,840 to 779,560 per fringe worker, even as the citywide figure fell from 1,132,280 to 1,050,800. Fringe employment rose from 916,833 to 1,150,102. Citywide, about 571,105 more office jobs and 27,886 fewer retail jobs were filled. The citywide mean alone misses both the geographic and sector differences.

The 30-minute count includes all active jobs, before skill filters, competition or delays. It is a proximity measure. The separate free-flow and hiring catchments count compatible, parking-adjusted positions within the work budget. Each is weighted by resident workers. District hiring times use choice costs. Only the citywide review reports independent final repricing.

### Opening the crossing

**The access hypothesis passed and the hiring hypothesis failed.** GP-126 keeps the positive crossing check active. Western free-flow compatible access rose from 792,886 to 2,231,652 jobs per worker. At hiring, western access fell from 689,336 to 574,184. Both arms hired one million western residents locally. Neither assigned a single western worker across the gap.

A repeat of the connected run found a minimum road round trip of 473 seconds. The cheapest hiring estimate was 42,115 seconds. All 150,000 compatible west-to-east block pairs were over budget. The five updates each placed approximately 3,471,427 workers citywide. The model still assigned about 52,269 west-to-east shopping visits. This rules out a missing connection and locates the immediate barrier in the estimated costs used to hire. It does not establish how much delay a real bridge would produce. Shopping uses its own frozen costs. Near-complete shopping allocation alongside large outstanding queues deserves scrutiny.

**The queued control also failed the hiring hypothesis.** The repeat with Adaptive routes produced identical opening, review and growth records. Switching to Queued capacity + adaptive routes on that opening retained zero west-to-east workers. All 150,000 pairs remained over budget, with a minimum hiring estimate of 54,825 seconds. The model assigned 44,315 west-to-east shopping visits. Total employment fell to 3,266,805, despite a 23.8-minute citywide commute and only 1,469 assigned workers above 90 minutes. Ranking policies by mean commute alone would reward the option that employed fewer people.

[GP-128 traces the crossing](highway-crossing.md) and repeats the opening without shopping vehicles. The eastern entrance dominates the return delay. In the control, hiring across the gap resumes only in round five.

### Numerical and performance review

| Opening and method | Pending | Deferred | Meter residual | Spillback risks | Allocated MB | Process peak MB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| One centre | 0 | 661,705 | 142 | 1,367 | 5,377 | 1,768 |
| Four centres | 0 | 761,289 | 223 | 2,117 | 5,626 | 1,819 |
| Divided | 0 | 374,135 | 16 | 1,180 | 4,728 | 1,819 |
| Connected | 169,717 | 690,541 | 1,051 | 1,372 | 5,414 | 1,819 |
| Connected repeat | 169,717 | 690,541 | 1,051 | 1,372 | 5,417 | 1,761 |
| Connected queued | 173,083 | 311,155 | 1,593 | 101 | 6,120 | 2,157 |

All six estimates reached five rounds, with 19 metering periods and 144 ten-minute service bins. All were unsettled. Final analytical service excess was zero. Pending and deferred totals count gate demand and can include multiple resources for one trip. Spillback risks identify possible constraints. Neither method models physical spillback. Physical movement, held or stranded vehicles and independent empirical accuracy are **NOT_MEASURED**. The queued work reservation ledger ended with zero backlog and less than 1e-7 deadline excess, while the combined review still had shopping overlap of 10.01 and unresolved queues.

One sequential Release run per row. Wall time covers snapshot creation through in-memory commit, excluding fixture generation, hashing, diagnostics, output and compilation. The connected repeat took 80.3 s and the queued comparison took 126.7 s. All were below the 180 s review threshold. The timings are indicative. Other test builds overlapped some runs. Allocations are cumulative current-thread bytes in decimal MB. Process peak working set is a high-water mark shared across each group of runs. No solver ran in parallel within a benchmark.

## Reproduce the comparisons

From the repository root with .NET 8, run the regular suite first. It includes GP-115 through GP-125. Run the longer experiments separately to avoid contention with unrelated benchmarks.

```powershell
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
& $dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP ("reference-cities-" + [guid]::NewGuid())
$env:MEGABLOCK_BENCH = '1'
try {
    & $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~ReferenceCityTests --logger "console;verbosity=detailed"
    Get-ChildItem -LiteralPath $env:MEGABLOCK_RESULTS -Recurse -Filter 'metro-*.json'
} finally {
    Remove-Item Env:MEGABLOCK_BENCH
}
```

The original run failed GP-126 and GP-127. The [live shopping feedback run](shopping-feedback.md) passes both checks. Check the assertion message. A failed stock balance or service check is a separate correctness issue. Each completed turn writes a report before comparing the two arms. Look at `Review` for the final commute and residuals, `result` for district outcomes, `feedback` for successive assignments, `westToEast` for pair eligibility and shopping and `growth` for changes at close. The GP-127 reports go under `control`. A missing minimum cost means no finite cost was observed. The west/east cut is at column 25. Only the divided layouts have a physical gap there.

### Opening fingerprints

The SHA-256 covers generated placements and stocks, template statistics, dimensions, year, traffic settings, highway nodes, links and exits in construction order. The model record is stored separately so a policy comparison can use the same opening.

| Opening | SHA-256 |
| --- | --- |
| One centre | `E9E9871907C2E35B28FA9CAA864FA450FB55CD3B7D08B5E4B001D885DC36B218` |
| Four centres | `11E8E3FD1E8BC8C336D07255D5E558CAEE1E873750CA78CAB10C580C1A606D6E` |
| Divided | `F1C6C8712D411CCB95E75DD344B26E3B0C136F61E207456977A853DB4E9B6623` |
| Connected | `F7ADFAF24F5620E6BF23D6D4249243BE343AD08B4AB7144541E14D6B2D112079` |

Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5` including the existing 9E and 10A–B changes. Model 1.0.0 SHA-256 `FCEB0BC9B9089C6307BBC353CE9F4E7F45BD42726F7BAB06DED8D9240E4D50C3`. Age schedule SHA-256 `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774`.
