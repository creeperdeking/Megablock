# Stage 6F.1–6F.5 result

11 December 2026. The LTM remains the only production road engine. This study adds experimental screening models and a point-queue loader, scores them on controlled fixtures, and does not switch the game over to them.

The frozen tree is the local tag `archive/traffic-ltm10-stage6e-reference`, commit `ea14c74a99e3e7c7352d0d5207b1a1490a1e7610`. The tag was not pushed. The CTM archive was left where it is. The host is the Intel Core i5-10210U, 4 cores, 8 logical processors, 17,007,267,840 bytes of RAM, Windows 10.0.26300, .NET SDK 8.0.428.

## Reference

The retained export `.godot/6d-v2/cold3.json` was hashed and read. It was not rerun. SHA-256 `0466FA95BB4925A5D76DDA3BF1E6E4260A46ADAF4F146118F74B3068382F1C98`. Input hash `9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F`. Elapsed 1,153.0209923 s, of which physics is 595.67 s and scheduling 367.36 s. Served mass 218,629.486 vehicles, home arrivals 172,239.452, end live mass 46,390.034, road exposure 905,438,942.68 veh·s, external queue exposure 299,617,354.94 veh·s, estimated state 299,943,968 bytes. The same directory's other exports are hashed in `docs/traffic/validation/strategic/manifest.json`. They are gitignored.

Junctions 55 and 39 were not classified. The retained export does not carry per-resource denial stages, and no new observer was added to `MulticommodityLtmRun`. The existing opt-in diagnostic trace was left unchanged so grants and results stay as they are. Metropolitan causality is `NOT_MEASURED`.

## What the fixtures show

1. **Static screening.** A single-resource point queue is exact on the declared cases: 0.8 veh/s for 1,800 s against 0.5 veh/s, then 0.2 veh/s, peaks at 540 vehicles, clears in 1,800 s and accumulates 972,000 veh·s. Raising service to 0.7 veh/s cuts that area by 80%, to 194,400 veh·s. A queue of 60 vehicles against 0.2 veh/s demand and 0.5 veh/s service clears in 200 s with area 6,000 veh·s; a trapezoid over the whole 600 s would be wrong. BPR at saturation 1 with the repository coefficients (alpha 0.15, beta 4) adds 15 s and 9,000 veh·s on a 600 s, 1 veh/s load. It has no memory. The uniform signal term is implemented separately and is not added to BPR or to the LTM.

   Independent queues confuse a starved resource with a bottleneck. With 1 veh/s through a 0.5 veh/s upstream cap and a 0.6 veh/s downstream cap, the downstream independent area is positive and the metered area is 0. The screen labels that downstream estimate as potential pressure. Two upstreams at 0.2 veh/s into a 0.5 veh/s merge produce the same kind of false primary: desired flow of 2 veh/s gives the merge a larger independent area than one upstream, while the metered merge area is 0. Raising the merge cap to 0.6 changes nothing. Raising an upstream cap from 0.2 to 0.35 veh/s reduces that upstream's area by more than 1,000 veh·s. The regret of trusting the independent ranking is that upstream benefit.

2. **Time alignment.** B0 shifts profiles by link travel time on the destination DAG. Two 27.648 s links, 55.296 s in total, deliver a pulse at that offset. The reporting bin is 600 s, and the loader does not spend 600 s per link. A departure at 86,000 s on a 1,000 s link is still in transit at midnight; none of it is wrapped into the morning. On these fixtures the mass balance closes and nothing arrives early. There is no citywide measurement of how much this changes the legacy simultaneous bucket map. That comparison is `NOT_MEASURED`.

3. **Independent delay as a player hint.** Per-resource areas are usable. The raw sum is not a city delay: the serial example's raw sum exceeds the metered sum by the entire false downstream queue. The de-duplicated reading is the metered chain, and even that is only as good as the declared topology. Spillback is a flag (`STORAGE_UNREPRESENTED` when the queue exceeds storage, `SPILLBACK_RISK` at 80% of storage), not a location. No employment or parking credit is taken from these queues.

4. **Capacity-constrained loader.** C matches the point-queue oracle on the isolated bottleneck, including the shifted arrival. It keeps the downstream queue empty while the upstream meters it, and grows that queue once the upstream cap is 0.8 veh/s against 0.6 veh/s, or once a 0.3 veh/s side flow joins a 0.5 veh/s discharge. Two streams of 0.4 veh/s into a 0.5 veh/s entrance take 0.25 veh/s each. A shared signal group of 0.4 veh/s limits two approaches to 0.4 together; two separate 0.3 veh/s groups each get 0.3. A closed branch serves nothing.

   Omitted spillback is material on the fixtures that need it. The open half of a blocked fork still departs. A three-link ring with 10 vehicles of storage per link still carries a 40-vehicle pulse and keeps serving it. C's flags say the queue is not occupancy and that spillback is omitted. Those scenarios still belong to the LTM.

5. **Journeys.** A and B are diagnostic only. B0 is conditional free flow. C's corridor tests are exogenous legs. The one-vehicle round trip is a virtual complete day inside that fixture: home arrival is zero before 29.9 s and one vehicle afterwards, the return waits for the activity credit plus 10 s, and a zero outbound cap produces no return and no home arrival. GP-017, GP-018, the 25-block weekday and the 208-block day were not loaded by C. Unfinished metropolitan stock stays the retained LTM figure, 46,390.034 vehicles, and was not reinterpreted.

6. **Cost.** The strategic fixtures and the registry checks, 18 tests, finished in 625 ms of Debug wall time on this host. That number is not a loading speedup. Candidate C was not run on the city, so there is no event count, memory or speedup for it. The LTM cold day remains 1,153.02 s. Dividing those two times would be meaningless.

7. **Recommendation.** Keep the LTM as the only full-day model. Use A and B as cheap screens, and show per-resource potential pressure rather than a summed city delay. Keep C as a study loader for serial and merge questions. Do not promote it, and do not start the activity-ledger redesign or a city exogenous run until an LTM binding trace exists and a city intervention list is declared from that trace. The holdout is two synthetic corridors, not the city: the 0.4 veh/s corridor improves when opened to 0.6 veh/s, and the 2.0 veh/s corridor does not.

## Scoreboard

| Model | Claim in this study | Aggregate error vs D | Tested-action ranking | Activity support | Spatial limit | Runtime | Memory | Status |
|---|---|---|---|---|---|---|---|---|
| A | Diagnostic BPR | Not measured | Not a loader | Not applicable | No queue | Fixture only | Negligible | Diagnostic |
| B0 | Conditional free flow | Not measured on the city; exact on the shift fixtures | Not applicable | Not applicable | No congestion | Fixture only | Sparse segments | Pass on fixtures |
| B | Diagnostic point queue | Not measured on the city; exact on the analytical queue | Flags starved resources; regret is the missed upstream benefit | None | Point queue, spillback flagged only | Fixture only | One state per resource | Diagnostic |
| C | Exogenous legs, plus one toy round trip | Not measured on the city; matches the isolated queue oracle | Correct direction on the serial, merge and holdout fixtures | Toy arrival-backed return only | Spillback not represented; ring still circulates | Fixture suite only; city not run | Not sized for the city | Feasibility on controlled cases |
| D | Physical weekday | Reference | City interventions not run | Retained cold day | Finite storage | 1,153.02 s retained | 299,943,968 bytes estimated | Reference, not rerun |

## Reproduce

```powershell
dotnet test tests/Megablock.Tests.csproj --nologo --filter FullyQualifiedName~StrategicStudyTests
```

`MEGABLOCK_BENCH` stays unset. The Release suite on this host passed 348 tests, skipped the same 9 opt-in benchmarks, and failed none, in 14 s. No L5 or L20 metropolitan day was run.

## Deviations

- No opt-in denial observer was added to the LTM. Metropolitan cause labels are therefore not measured, rather than inferred from occupancy.
- Candidate C was not connected to `PhysicalRunInput` or the activity ledger. The stop is the activity redesign and the missing city binding list, not a failed conservation fixture.
- GP-S08 is `NOT_MEASURED` on purpose, before any candidate city score existed.
- Uniform signal delay is available and is not mixed into BPR or into the LTM.
- The production worker, settings invalidation and overlays were not changed.

## Not started

Stage 6F.6 activity-ledger simplification, accessibility horizons, a strategic engine switch, LTM parallelism, highways, and congestion-aware routing.
