> Historical evidence. The [LTM10 migration](ltm10-migration.md) supersedes the R0 decision, comparison gates and reproduction commands. Run legacy tools only from the archive branch.

# Stage 7D.5 physical engine decision · 11 December 2026

**Use aggregate CTM R0 at 5 seconds for Stage 6D.** This is a provisional engineering target for return accounting. Keep mixed LTM at 5 seconds as the sole alternative. The current game continues to call `DynamicDay.Run`. No production switch or home attribution is part of this decision.

Use the frozen implementation at `ed77af743e9295a150163cc73258263c94c4b0c1` through `PhysicalRunInput.Compile` with standard resolution and `AggregateRun.Start`. R0 uses a 100 m target, four 96 m cells on standard 384 m roads, speed 50 km/h, nominal backward wave 5 m/s, jam density 0.28 veh/m, capped capacity 1 veh/s and 107.52 vehicles of storage. The actual grid is 120 steps per 600 s bin on this save. Recompute the CFL limit for future shorter sections. Keep the 1e−8 CTM cleanup ledger. The matched triangle used in the causal experiment has a 4.80769 m/s wave and is a separate reference.

## Why this choice

**The largest differences followed the outside network.** Both local models reproduced the near-jam state on 1771 with CTM boundary conditions and a peak near seven vehicles with LTM conditions. At 636 both reproduced the long recovery under LTM conditions. The crossed runs show why a single autonomous city comparison cannot establish that one model suppresses congestion everywhere.

**Important differences persist within the same neighborhood.** At 636 under identical LTM boundaries and a 1.25 s grid, C16 and mixed LTM differ by only 1.25% in focal road time. Across all eight roads the gap is 11.6% (3.436 vs 3.835 million veh·s). Approach 637 peaks near 8 vs 30 vehicles and road 46 accumulates 667,000 vs 913,000 veh·s. On the other tape, 637 peaks near 94 in C4 and 42 in L5. Those queue shifts could change which residents reach activities before a return window. We have no observations establishing the correct degree of bypass on shared lanes.

**Mixed LTM remains faster, but its local access sensitivity and unresolved redistribution on 637 make adoption premature.** The blocked-turn control shows why ordering matters, while the two focal replays give no decisive reason to impose strict FIFO on two running lanes. No new ordering variant is justified. R0 wins on continuity under the decision matrix. Empirical accuracy remains unknown for both. The matched experiments establish mechanisms and do not directly validate every R0 congestion episode.

## Performance and limits

The retained three-process R0 outbound benchmark measured 34.65 s to 09:00 and 121.77 s median to midnight (109.56–232.16 s), 119.01 s median physics, 2.69 s median setup, 4.16 s median slowest bin, up to 279.2 MB process working set, 15.08 MB estimated arrays and 13.10 MB integration allocations. It misses all three latency targets of 10, 60 and 1 s. L5 took 80.33 s median, about 1.52 times faster. L10 took 30.87 s and L20 took 14.00 s in just one sample. Both faster steps failed the shared-access flow screen. These samples cover outbound trips only. The first bounded performance experiment should measure skipping empty cell slots in R0 against exact arrival, queue and cleanup parity, given 926 million recorded commodity visits.

The 144-bin R0 run retained about 1.09e−7 vehicles and recorded 0.000819 removed. L5 retained ten eligible slots totaling about 4.24e−8 vehicles. Missing-phase request and critical-ratio thresholds can strand tiny demand on a legal open route. This is a termination defect distinct from storage gridlock. Require a regression-tested carryover or numerical-removal policy before production. Preserve zero service for actually closed movements. No observed above-tolerance physical failure disqualified either engine.

## Stage 6D handoff

1. Keep a common injection schedule and separate scheduled, queued and actually admitted quantities by origin access, destination, purpose and leg. Record actual sink grants with destination, purpose, leg, arrival access and interval end. Freeze offers and prior state, allocate once, commit, then publish deterministic events. Schedule returns no earlier than the next step.
2. Balance source queues, on-road inventory, parked arrivals, released returns, completions and numerical removal by key. Destination totals alone cannot identify which home arrived when one origin was blocked. Resolve that attribution before using destination totals to create return trips.
3. Before switching the game, validate endogenous returns, a complete metropolitan day, cold and optional warm starts, departure-curve edit invalidation, conservation, latency and usability. Keep static mixed movement demand and signal sinks sharing through service explicit. LTM speed reporting remains unvalidated. Future short connectors, explicit highway junction types and shared block resources need their own capacity and stability checks.

The narrow condition for reconsidering L5 is a defensible lane-interference rule for approach 637 and a local access check that resolves the observed step sensitivity. Stage 6D can proceed on R0 now. See the [evidence and reproduction appendix](engine-evidence.md).
