# Strategic traffic study

This directory is the Stage 6F.1–6F.5 experiment. The production road engine is still the mixed multicommodity LTM. Nothing here selects a solver, changes the worker, or feeds the economy.

## Models and what they may claim

| Id | Code | Claim |
|---|---|---|
| A | `AnalyticalDelay.Bpr` and `VolumeDelay` | Desired-flow cost. No arrivals and no admitted throughput. |
| B0 | `FreeFlowProfile` | Arrival times conditional on every capacity constraint being nonbinding. |
| B | `PointQueueLaw` and `SerialScreen` | Potential delay on one resource, or on a declared chain. An independent area is not an end-to-end journey. |
| C | `PointQueueNetwork` | Capacity-constrained virtual queues. Exogenous legs, or a toy arrival-backed round trip. No spatial spillback. |
| D | `MulticommodityLtmRun` | Finite-storage reference. Unchanged by this study. |

A virtual queue is not road occupancy. `STORAGE_UNREPRESENTED` means the point queue no longer fits on the link. It does not say where the spillback would sit. `SPILLBACK_OMITTED` is always set on C.

Missing numbers are `NOT_MEASURED`. They are not zeroes. `StudyHash.Numeric` hashes the numerical payload only, with missing values spelled out, so a timing field cannot change the hash.

## What was frozen

`manifest.json` records the local tag `archive/traffic-ltm10-stage6e-reference` at `ea14c74a99e3e7c7352d0d5207b1a1490a1e7610`. The tag was not pushed. The CTM archive was not moved.

The retained cold day is `.godot/6d-v2/cold3.json` (ignored, hash in the manifest). Its elapsed time is 1,153.02 s and its home arrivals, exposure and served mass match the Stage 6E report. Those scalars were read, not recomputed. `.godot/6d-v2` is not in git.

## Run the fixtures

From the repository root, with `MEGABLOCK_BENCH` unset:

```powershell
dotnet test tests/Megablock.Tests.csproj --nologo --filter FullyQualifiedName~StrategicStudyTests
```

GP-S01 through GP-S09 are listed in `scenarios.json`. The normal suite also runs `TrafficRegistryTests.StrategicScenariosKeepTheirClaims`.

Stage 6F.5A measured exogenous city loading. The report is [stage6f5a-results.md](../../stage6f5a-results.md). Full-scale outbound C is performance limited. The binding trace and any causal city score stay `NOT_MEASURED`. Do not start a new endogenous metropolitan LTM day from this study.

C3 is a separate research estimator, documented in [c3-results.md](c3-results.md). It replays a few OD paths through local gate fits. A fit is not a physical grant, a virtual queue is not occupancy, and the LTM remains the production engine. Approximations in that note apply only to explicitly labelled diagnostic estimates. The LTM hard gates are unchanged.

## Reading a result

- A and B do not pay return credits. A desired return profile is a scenario assumption.
- B0 may be treated as a conditional arrival model only on a fixture that has checked the nonbinding assumption, or on the analytical free-flow tests.
- C conserves its own virtual stock. A closed movement serves nothing. A ring can keep circulating when the LTM would be jammed; that row is `NOT_REPRESENTED` for spatial claims.
- The one-vehicle round trip in `ProfileRoundTrip` is arrival-backed inside that fixture. It is not GP-017, GP-018, or a 25-block weekday.
