# Adaptive averaging and commute targets

> Historical experiment. The standalone tools described here are on `codex/archive-traffic-diagnostics`. See [City simulation](turns.md) for the current interface.

**Decision.** Keep adaptive averaging as a comparison in **Traffic simulation → Job access → Test averaging**. The gradual variant met the 90% target among filled jobs on both large layouts. Neither reached the mean-time review band or the convergence checks. Concentrating employment still left 1.48 million unmatched workers. **Preview turn** and **Next turn** keep the standard bounded calculation. An averaging test cannot be committed, and the next standard calculation uses the saved city's expectations. [Turn rules](turns.md) cover departures, vacancy and eligibility.

The test uses the same fixed residents after the distance check and the same job supply as the standard calculation. It keeps the original time-only job weights and fixed floor-based shopping. The standard [economic turn](markets.md) now also varies wages, customer choices and staffing. The historical comparison below isolates averaging before those changes. The test starts at free flow, even after a previous turn. It currently requires a single labour market. Separate retention by qualification would need explicit group-by-destination ledgers so an aggregate blend could never fill restricted jobs with ineligible workers.

## What was measured

Two synthetic layouts each have 2,000 blocks, ten million residents, five million workers and five million jobs. They are the GP-039 cold inputs. Every residential block has a free-flow opportunity in both cases. There are no distance departures in either experiment. The share among **filled** jobs measures the experience of people with work. The share among **all** positions shows how much of the available employment the city can actually fill within the time target. Neither credits an unmatched worker with a zero-minute commute.

Measure each installed distribution against the delays estimated from **its own traffic**. Report the mean morning plus evening time across assigned workers, including the longest commutes. The objective uses a strict threshold below 90 minutes. Exactly 90 minutes remains legal for assignment. The 55–65 minute band is an interpretation of “about an hour” for review. Short commutes are never lengthened to achieve that figure.

| Layout | Method and updates | Under 90, filled | Under 90, all | Mean min | Unmatched | Would change | Shift s | Time s |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Distributed | Current 3 | 98.83% | 98.83% | 40.9 | 0 | 6.00% | 173 | 59.5 |
| Distributed | Current 10 | 86.71% | 86.71% | 48.1 | 0 | 14.31% | 464 | 139.1 |
| Distributed | Adaptive 10 | 98.23% | 98.23% | 44.2 | 194 | 2.48% | 77 | 78.5 |
| Distributed | Gradual 14 | **98.99%** | **98.99%** | 44.0 | 53 | 1.70% | 57 | 95.4 |
| Eastern | Current 3 | 80.98% | 56.39% | 55.1 | 1,517,994 | 37.15% | 833 | 36.1 |
| Eastern | Current 10 | 71.63% | 49.65% | 92.2 | 1,534,154 | 33.00% | 1,608 | 89.4 |
| Eastern | Adaptive 10 | 61.03% | 45.39% | 111.7 | 1,280,899 | 38.03% | 1,900 | 71.7 |
| Eastern | Gradual 14 | **92.52%** | **65.17%** | 51.0 | 1,478,189 | 12.99% | 180 | 90.4 |

**Would change** measures the minimum share of the entire workforce that would switch workplace or employment status in a fresh match without retention. **Shift** adds the worker-weighted absolute morning and evening cost changes. Both use a common half-step expectation update for the final diagnostic. The proposal is discarded. Compare these with the 1% and 30 s review thresholds. In the eastern case the last small price steps made the response look much smaller. An independent check still found 13% of workers would switch. The gradual variant helped relative to ten ordinary updates, though the additional rounds and changed weights are combined in this comparison.

## Methods and limitations

- **Current** uses the first raw delay estimate, then 50% new and 50% prior expectations, replacing assignments on each update.
- **Adaptive** tracks the sign of each home-to-workplace flow change. On reversal, retain half of the proposed decrease in a still-eligible match. On repeated reversals retain up to four fifths. A continuing direction resets retention. Keep the common eligible mass, release every newly ineligible match immediately and scale proposed increases against both remaining worker and job margins. Run the existing allocator on remaining workers and vacancies, including its single exchange repair. This can leave more people unmatched than an allocation from scratch. Audit stocks, non-negativity and eligibility after each pass. The history needs one signed byte per pair, about 4 MB at 2,000 blocks.
- **Gradual** retains the adaptive rule and starts with the same three price updates. New estimates then get weight 1/8 through update eight and 1/16 through update fourteen. This follow-up was chosen after the first eastern test oscillated. No threshold was changed. The in-game test and the study use the same retention and weighting code. The study reconstructs raw costs by inverting the linear expectation update. The in-game final check prices raw times directly before computing the independent response.
- Worker exits require proof from the legal lower bound. A poor match, a large residual, or a temporarily expensive feasible route cannot cause migration. Road pressure is statistical, with no physical propagation of spillback. The gradual diagnostic ended with zero virtual backlog and zero unmet shopping, 244 / 167 unresolved offers, 1,034,901 / 946,551 deferred offers and 2,228 / 1,950 spillback risks (distributed / eastern). These are resource-level counts. No physical departures, arrivals, held vehicles or stranded stocks are measured. Independent calibration GP-027 remains open.

## Reproduction

[Registry](validation/scenarios.json) entries GP-041 and GP-043. [Per-round results](validation/adaptive-results.csv) use seconds, worker or position counts, fractions and bytes. A row with completed = k prices assignment k and reports the response to that pricing. An empty change on the final row indicates no further installation. Run one benchmark at a time. The ordinary suite also covers distance departures, a missing return route, a worker shortfall after qualification changes, the 90-minute boundary, save and reload, a rejected experimental commit and the reversal rule.

```powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/adaptive-' + [guid]::NewGuid().ToString('N')
foreach ($method in 'Compare','SlowerPrices') {
    & 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~AdaptiveStudy.$method"
    if ($LASTEXITCODE) { throw 'Study failed' }
}
```

Local working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8` with the planning changes. Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428, one sequential worker and one sample per method and layout. The GP-041 and GP-043 probes preceded moving their retention code into the application. Each starts with a tiny warmup. GP-041 uses distributed then eastern, current then adaptive, sharing identical route setup charged to each. GP-043 uses eastern then distributed. Input hashes of serialized parcels and traffic settings are `0154B1AB2AC947ECC0ED87A8565426D3A68DA511ED55C342AFBCAB5F93B005A2` and `6CF07E4BEF86990269D0EC4293460D9F4749CBE70FB69111F0EC20D2221C2EC9` for distributed and eastern respectively.

The 180 s review target includes graph preparation, 144 ten-minute bins grouped into 19 consecutive periods, metering, cost sweeps, matching, per-round checks and final diagnostic. Round-three readings include the calculation of the following response. Excludes input generation, hashing, executable compilation, logging, editor rendering, persistence and physical simulation. No wall-clock cutoff affects the deterministic result. Timings vary with machine load. The gradual cases cumulatively allocated 7.49 and 4.29 GB on the calling thread, with a process peak of 1.46 GB. One sample cannot demonstrate a speedup or guarantee a three-minute turn.
