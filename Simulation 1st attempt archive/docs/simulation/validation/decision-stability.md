# Does the bridge still help after another round?

**Use Fractional + spillback + adaptive routes with shopping feedback.** This is the developing-turn default. A historical method remains part of its saved report. Opening a map or rewinding selects the current default for the next forecast. Earlier warm-start keys lack the fractional marker, so the first new forecast rebuilds travel expectations. Discuss any older model with the user and obtain agreement before running it.

[Scenario registry](../../traffic/validation/scenarios.json) · [Paired study](../../../tests/DecisionStudy.cs) · [Current turn rules](../../traffic/turns.md)

[Phase 10D](commute-diagnostics.md) follows up on these results with commute distances on either side of the budget and late-round changes in traffic. The current benchmark now includes those observations and subtracts the replay time from its reported solver time.

## Read the decision

The intervention adds the second interchange on a highway across a gap. The road and the western exit exist in both openings. Homes and shops are split equally across the two banks and all office positions are on the east. A crossing assignment confirms connectivity. A useful job also needs a tolerable daily commute after all other workers and shoppers have made their choices.

Count western residents employed **strictly below** 90 minutes per day and check citywide results for displacement. The actual choice limit is inclusive at 5,400 seconds. Report assignments above that limit separately after independent repricing. The daily mean is a diagnostic. Check shopping, residential rents and business risk separately. A small change in total employment could hide substantial changes for one bank.

## Ten million residents, 2,000 blocks

**The bridge works. The size and even the sign of its employment benefit depend on the round.** The divided arm had no cross-bank hires in either direction across all 30 rounds. With both exits, western residents were assigned to 13,017 eastern jobs at the final check. Three rounds earlier the estimate was zero. Keep the 30-round ceiling while investigating this. A five-round shortcut would tell the player a materially different story.

| Round | West to east hires | Change in total hires | Change in city hires below 90 min | Change in western hires below 90 min | Fewer unmet visits |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 5 | 9,415 | −11,866 | −5,723 | +6,612 | −18,233 |
| 10 | 1,051 | −630 | −9,665 | −3,181 | +80,659 |
| 15 | 1,862 | +1,700 | −20,046 | −136 | +71,380 |
| 20 | 8,362 | +7,326 | +8,155 | −4,244 | +49,353 |
| 25 | 339 | +213 | −3,863 | −3,070 | +31,506 |
| 26 | 43 | −83 | +32,536 | +1,267 | +20,353 |
| 27 | 0 | −133 | −24,689 | −4,280 | +18,973 |
| 28 | 2,170 | +1,984 | +10,459 | +2,017 | +14,332 |
| 29 | 11,819 | +11,485 | −22,613 | +6,785 | +11,118 |
| 30 | 13,017 | +12,360 | +33,674 | +3,243 | −3,093 |

Changes compare connected against divided at the same round. Positive values favour the connection. The final citywide difference combines about 12,360 extra hires with 21,314 fewer over-budget assignments. Most of the gain is outside the western bank. The mean advantage in below-budget hires over the last five rounds was 5,873 citywide and 1,806 in the west. Over the last ten it was 7,664 citywide and −245 in the west. These are sensitivity checks on correlated estimates. Neither average is a feasible allocation to commit.

### What settled

| Final check | Divided | Connected |
| --- | ---: | ---: |
| Employed | 3,471,427 | 3,483,787 |
| Below 90 minutes | 3,408,619 | 3,442,293 |
| Above 90 minutes | 62,808 | 41,493 |
| Mean daily commute | 45.64 min | 44.68 min |
| Mean outward and return | 22.31 and 23.33 min | 21.61 and 23.07 min |
| Mean absolute commute pricing error | 110.9 s | 112.5 s |
| Changed assignments | 0.72% | 1.15% |
| Unserved shopping visits | 204,254 | 207,346 |
| Positions at risk | 1,118,147 | 1,110,332 |
| Five-round economic window | Passed | Passed |
| Independent commute review | Failed | Failed |

Both runs reached the cap. The [economic test](../../../src/Model/EconomicStability.cs) measures the spread within each city. The connected arm's employment varied by 0.36%, the mean by 51 seconds and the share below budget by 1.38 percentage points. Those spreads fit inside the thresholds but can overwhelm the difference between two similar cities. The [commute review](../../../src/Model/CommuteOutcomes.cs) separately requires at most 0.01 over-budget assignments and at most 30 seconds of mean absolute cost error. Both criteria failed in both arms. Unfinished queues did not explain this result.

Extra rounds substantially reduced drift in local employment rates and housing rents. Comparing the connected round 5 projection with round 30, the local employment rate moved by at least three percentage points for 38.4% of workers. Rent per land area moved by at least 5% for 33.1% of occupied homes. Comparing 25 with 30, those figures fell to 2.5% and 0.7%. Across those last two checkpoints, three office blocks and four retail blocks switched sides of break-even. In the divided city ten office blocks changed loss status despite almost identical aggregate hiring. Both cities recorded zero moves, arrivals, new capacity and closures on this turn.

The stability window omits shopping access and profit margins. In the connected city alone, estimated unmet visits rose by 36,638 during rounds 26–30. The western hiring effect was also sensitive to the observation window. Read out the intervention difference and affected districts alongside the citywide test. For a next experiment, measure combined recruitment across the shared ramps and test damping their rebound inside fractional hiring. Track unmet shopping, pricing error and market decisions alongside runtime. Keep the 90-minute eligibility rule and the independent review.

## One million residents, 200 blocks

The divided arm stopped at round 8 with 347,143 hires below 90 minutes, including 100,000 western residents, and 22,835 unserved shopping visits. No one crossed. On the connected map the estimate was still oscillating at the 30-round cap.

| Connected round | West to east hires | Of those below 90 min | All western hires below 90 min | City hires below 90 min | City over 90 min |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 5 | 16,325 | 3,606 | 98,910 | 341,407 | 14,407 |
| 8 | 6,054 | 6,054 | 102,759 | 349,620 | 0 |
| 25 | 9,151 | 9,148 | 107,024 | 354,166 | 3 |
| 26 | 14,910 | 2,990 | 101,109 | 348,176 | 11,997 |
| 27 | 11,534 | 11,534 | 109,917 | 357,059 | 0 |
| 28 | 17,115 | 635 | 99,207 | 345,709 | 16,997 |
| 29 | 5,168 | 5,168 | 104,072 | 351,215 | 0 |
| 30 | 13,517 | 4,305 | 103,241 | 350,332 | 9,264 |

In a matched comparison at round 5, opening the interchange cost 5,736 citywide hires below budget. At round 8 it gained 2,477. At the two independent stops it gained 3,189. The last five connected estimates range from 1,434 fewer to 9,916 more than the **stopped** divided result. The bridge eliminated the estimated unmet shopping at every one of those five checkpoints. The connected mean of 23.8 minutes and the divided mean of 19.9 minutes both fall below the 40–75 minute review band.

The cycle is visible in the individual rounds. In round 28 almost the entire cross-bank allocation became too expensive after repricing. Round 29 cut demand and all crossings fit. Round 30 rejected no previous over-budget work and refilled the link. Of the 9,264 workers over budget, about 9,212 were west-to-east. Fractional hiring bounds quantities for specific home and job pairs. Many different pairs can independently expand through the same bottleneck. A shared limit on the combined rebound is a candidate for a controlled follow-up. The separate reopening guard in `EmploymentFeedback` currently applies to two historical methods. Its effect on the fractional model remains untested.

Between rounds 25 and 30, 9% of workers were based in blocks whose employment rate changed by at least three percentage points. Occupied rental income per land area changed by at least 5% for 9% of occupied homes. One retail block crossed the break-even line. Estimated positions at risk fell from 86,723 to 70,256. The actual five-round stability test found only 87% worker and 85% home coverage, below its two 95% requirements. The mean ranged across 6.8 minutes. The small final reassignment share of 2.5% alone was misleading.

Neither opening produced moves, immigration, construction or business closures on this turn. These are full designs with no development pipeline and no preceding loss history. Changes in margins and first-loss exposure indicate risk. They cannot establish subsequent survival or the attractiveness of a vacant building site.

## Measurement and reproduction

GP-132 checks the default and warm start. GP-133 starts each arm from 2020, holding the economic stocks fixed within each forecast. One observer in the test build reads each assignment priced on its own traffic. Every fifth round it projects the same closing decisions on a disposable copy. The actual turn commits once in memory. The study checks the projected city totals against the real close when the final round is sampled. The comparison script uses only recorded rounds, with a separate comparison at independent stops. For local comparisons it weights by the later workforce and occupied homes and uses the smaller rent as the denominator.

GP-134 covers a separate inner loop in the spillback calculation. Proportional reductions can circulate around a cycle after 384 sweeps. The solver now follows positive grants of the same travel class to a queue with spare inflow or a trip end and withdraws the same amount along the path. Unsatisfied requests stay pending. It checks supply before proceeding, uses tighter per-road supply precision and sums requests and finishes with compensated arithmetic. The daily balance tolerance remains 1e-5 and the service and storage tolerances remain 1e-7. An unresolved deficit still fails the calculation.

Use a fresh output directory for each run. The two benchmark methods write separate subdirectories. Run one filter at a time for timings.

```powershell
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
$env:MEGABLOCK_RESULTS = Join-Path $env:TEMP ("decision-" + [guid]::NewGuid())
$env:MEGABLOCK_BENCH = "1"
try {
    & $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.DistrictDecision
    python tools/traffic/decision_study.py (Join-Path $env:MEGABLOCK_RESULTS district)
    & $dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DecisionStudy.BridgeDecision
    python tools/traffic/decision_study.py (Join-Path $env:MEGABLOCK_RESULTS metro)
}
finally {
    Remove-Item Env:MEGABLOCK_BENCH
}
```

Local Release observations on the working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5`. One measured run per arm. The clock covers snapshot creation through in-memory commit, subtracting time spent in the observer. Allocations cover the current thread excluding the observer. Process peak includes the runner and instrumentation. Other local build and test activity overlapped parts of these runs, so timings are indicative. Ten-minute bins, separate outward and return estimates. No physical trajectories, activity credits or empirical validation. GP-027 remains open.

| Opening | SHA-256 | Seconds excluding observer | Allocated MB |
| --- | --- | ---: | ---: |
| 2,000 connected | `F7ADFAF24F5620E6BF23D6D4249243BE343AD08B4AB7144541E14D6B2D112079` | 1,166.8 | 17,996 |
| 2,000 divided | `F1C6C8712D411CCB95E75DD344B26E3B0C136F61E207456977A853DB4E9B6623` | 803.3 | 17,232 |
| 200 connected | `5F7B87E4645CC2E43EA7C19EBD7D185013B8926BA4093975F46AF0605FE94032` | 28.3 | 729 |
| 200 divided | `D190C547128D7723FC532F0760ECA4BA7B9B3DB5FC072934B63CA7B531157C7B` | 5.3 | 304 |

The 2,000-block pair peaked at 2.74 GB. Both exceeded the 180-second review target. The connected arm alone took 213 seconds to reach the first repriced round. Cutting late rounds cannot meet the target on this run. Both ended with less than 2e-7 queued, zero held, zero deferred and zero metering residual. Maximum measured service excess was below 1.2e-11. The peak and cumulative allocation measure different things. These are local results with a cold opening, one thread per solve and no file saves.

The 200-block pair peaked at 245 MB. Both arms ended with less than 1e-8 queued, zero held, no deferred demand and no metering residual. Maximum measured service excess was below 4e-12. Parameter digest `FCEB0BC9B9089C6307BBC353CE9F4E7F45BD42726F7BAB06DED8D9240E4D50C3`. Demographic schedule SHA-256 `8E8EDB36F0E2C155F1F8B5DD1ECEE808A68BF5C85A5E29A235689041FB03A774`.
