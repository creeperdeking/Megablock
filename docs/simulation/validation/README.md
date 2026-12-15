# How to check a model change

**Current model** · Use the developing turn with **Fractional + spillback + adaptive routes** and shopping feedback. See [the full-turn stopping study](stopping.md) for the latest comparison. Discuss any older model with the user and obtain agreement before running it. Historical results retain their original method.

[Handbook](../README.md) · [Test contracts](../../traffic/validation/scenarios.json) · [Benchmark instructions](../../traffic/validation/README.md)

[GP-171 on live district bids and compute time](../../../tools/la-preview/benchmark/live-districts.md) ranks the opening and first feedback update separately.

[GP-170 on workplace district bids](../../../tools/la-preview/benchmark/district-bids.md) pools compatible wage bids in the live completion auction.

[GP-169 on hierarchical employment weights](../../../tools/la-preview/benchmark/hierarchical-work.md) tests the 1,500-district prototype against the live opening market.

[GP-168 on employment districts](../../../tools/la-preview/benchmark/labour-grid.md) compares opening catchments, commute classification and redistribution risks across candidate spatial scales.

[GP-167 on road-capacity refills](../../../tools/la-preview/benchmark/selective-refills.md) checks which grants and loads can be reused when a limited road cuts hiring offers.

[GP-166 on live sampled hiring](../../../tools/la-preview/benchmark/live-contracts.md) checks indexed gravity weights, reopening vacancies, bridge access and saved price compatibility.

[GP-165 on fractional employment contracts](../../../tools/la-preview/benchmark/contracts.md) compares sampling small wage offers with the full developing turn, including neighbourhood changes and a bridge intervention.

[GP-164 on grouped bids and road refills](../../../tools/la-preview/benchmark/compact-refills.md) checks frozen proportional bids, shared route grants and directional availability.

[GP-163 on sparse employment candidates](../../../tools/la-preview/benchmark/sparse-employment.md) checks ordered eligibility, changing vacancies, wage thresholds and repricing against exhaustive enumeration in the same allocator.

[GP-162 on shared commuting routes](../../../tools/la-preview/benchmark/shared-routes.md) checks both directions, active branches, the granted reload and the original release order for road-capacity refills.

[GP-160 on accessibility, coupled employment and housing indicators](../../../tools/la-preview/benchmark/pipeline.md#accessibility) checks purpose-specific reachability, released pay and vacancy balances, stage counts and agreement between monitored and closing rents.

[GP-159 on grid and road capacity boundaries](../../../tools/la-preview/benchmark/pipeline.md#grid-capacity-and-comparison-boundaries) checks stock alignment, live method selection and return-leg cuts across competing slots.

[GP-158 on turn profiling and workspace reuse](../../../tools/la-preview/benchmark/pipeline.md) checks independent forecasts, cancellation, stage accounting and economic results when routes are reused.

[GP-157 on the adaptive preview](../../../tools/la-preview/benchmark/adaptive.md) checks stock conservation and connectivity when dense sites split and nearby sites pool. [GP-161](../../../tools/la-preview/benchmark/quadtree-turns.md) covers the live quadtree, publishing results to original placements and restoring area reports on rewind.

[GP-149](stopping.md) compares alternative stopping points with the actual close, including local changes and the availability of business rent estimates. It uses [pay-aware hiring](pay-bids.md) and [shared corridor capacity](corridors.md).

[GP-142 on unresolved workers and metropolitan runtime](turn-profile.md) separates deferred hires, pay trims and ordinary allocation residuals. It also measures where the first two metropolitan updates spend time.

[Phase 10D commute diagnostics](commute-diagnostics.md) separates distance from 90 minutes, retained and replaced assignments, route changes, work pressure and shopping pressure. The separate 200-block hiring experiment retains travel-time preferences.

[Run the reference cities](reference-cities.md) for ten small decisions and three metropolitan layouts. The comparison includes the open and closed crossing, solver diagnostics and the first results.

[Shopping feedback and recovery](shopping-feedback.md) follows the original crossing diagnosis with GP-129 through GP-131.

## Choose evidence that answers the question

| Question | Existing comparison | Read together |
| --- | --- | --- |
| Can a worker reach the site? | GP-028 asymmetric journey and GP-092 interchange | Eligibility, time in each direction and connectivity |
| Does a connection improve a neighbourhood? | GP-079 bypass, then an evolving run on the same initial map | Travel time, worker catchment, hires and displaced demand |
| Do local shops retain retirees? | GP-099 proximity and GP-110 housing equity | Affordability, staffed shopping access, waiting and exits |
| Can an unprofitable firm move? | GP-111 repeated losses with and without a viable site | Withdrawals, overlap, transfers, staffing and next-turn hiring |
| Does the city respond to zoning? | [GP-098 five matched interventions](../../traffic/uniform-interventions.md) | Employment, household access, local effects and total outcomes over time |
| Did the parameter extraction change anything? | GP-113 configuration and GP-114 exact outcomes | Saved assumptions, per-block decisions, assignments, prices, cost tables and stocks |

Before running a comparison, state the player decision, affected population, expected direction, time horizon and disconfirming result. Preserve the opening city and designs. Vary one intervention. Keep fixed-demand transport comparisons separate from evolving cities. When a solve is provisional, check whether a different numerical setting could reverse the decision.

GP-112 changed retirement equity and business behaviour together. To attribute the effects, a future experiment should compare all four combinations from a common opening. The existing two trajectories cannot separate the effects.

## Reproduce the parameter checks

Run from the repository root with the .NET SDK. The first command runs regular regressions. The second test opts into two in-memory commits on the unchanged local Uniform zoning city. It writes results to a fresh directory, without modifying the map.

```powershell
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
& $dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP ("megablock-parity-" + [guid]::NewGuid())
$env:MEGABLOCK_BENCH = '1'
try {
    & $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~SharingStudy.ParameterParity
} finally {
    Remove-Item Env:MEGABLOCK_BENCH
}
```

The catalogue test compares the rendered [parameter table](../parameters.md) with the compiled fields. Set `MEGABLOCK_EXPORT_PARAMETERS=1` and point `MEGABLOCK_RESULTS` at a scratch folder to export `parameters.md` during `ParameterTests.Catalog`. Inspect the changes before updating the handbook. The export never changes a saved outcome digest.

## GP-114 evidence for 1.0.0

The working tree was based on `4150727a616507e2aa589a9a9d965ed0281681e5` with the pre-existing 9E work. The baseline was captured before replacing numerical inputs. [The fixture](../../traffic/validation/parameter-parity.json) contains the original per-turn results as SHA-256 digests and the expected versioned model hash. The baseline city SHA-256 was `A710BE971D225F240BB8DF9980BC1C2503EF3117545E9CAFC13057EA59E7437C`. The age schedule file SHA-256 was `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774`. The original local map, designs and a compatible .NET runtime are required. The fixture contains no playable save.

[OutcomeFingerprint](../../../tests/OutcomeFingerprint.cs) checks the serialised closing city including per-block stocks, last reports and warm expectations, all block growth decisions, constrained hiring with OD tuples, the shopping assignment and the two priced work cost matrices. It excludes only round wall-clock durations and the newly added parameter record from the city comparison. Separately, per-block study output and non-performance aggregate measurements matched in both years. The [study](../../../tests/SharingStudy.cs) checks population, jobs, dwellings, entry bounds and the opening hash on each commit.

One baseline trajectory and two post-extraction trajectories used 367 blocks, fractional adaptive hiring with spillback and up to 30 rounds. All ten outcome digests matched in each repeat. Runtime spans snapshot creation through in-memory commit, excluding loading, fingerprint calculation, report writing and UI. Allocations cover the calling thread only. Background workloads differed, including compilation. These times do not establish a performance change.

| Close | Before | First comparison | GP-114 repeat | GP-114 allocation | Mean commute | Hires over budget |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 2008 | 57.75 s | 53.34 s | 71.98 s | 1,263 MB | 44.87 min | 7,315 |
| 2010 | 55.20 s | 60.78 s | 59.48 s | 1,298 MB | 44.77 min | 11,311 |

Both turns remained unsettled after 30 rounds with 19 metering periods and 144 ten-minute service bins. The final review had less than 0.000002 queued demand, zero held, residual and deferred demand, and less than 1e-7 unserved shopping and analytical service excess. This is a statistical estimate with no physical propagation step. Physical stranded stock and empirical accuracy are unmeasured.

If a digest differs, first identify the earliest turn and component. Check input assets, effective traffic and policy flags, runtime, serialisation and ordering before changing code. A numerical discrepancy can be real even if the final population looks identical. A deliberate future behaviour change needs its own documented comparison. Preserve the original evidence.
