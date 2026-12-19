# Surface traffic through an offset grid

**Working design, 15 December 2026.** The first experiment tests how to distribute a known amount of travel towards a destination. It runs separately from the editor. Demand, congestion and economic feedback are later questions.

## What stays fixed when traffic changes

Development blocks hold residents, jobs, amenities and [internal street patterns](block-composition.md#street-patterns-for-the-first-traffic-model). Shift a second grid by 384 m on both axes. Each 768 m circulation cell now surrounds one intersection, four half-boulevards and four quarters of neighbouring development blocks. Include the outer row and column of intersections. A 256 × 256 development map has 257 × 257 possible circulation cells.

```text
                  North face
             ┌────────╥────────┐
             │   NW   ║   NE   │
             │        ║        │
   West face ╞════════╬════════╡ East face
             │        ║        │
             │   SW   ║   SE   │
             └────────╨────────┘
                  South face
```

The **entire northern face** can carry traffic. The north arm of the boulevard crosses it at the centre, and the NW and NE neighbourhoods contribute local streets to either side. A shared boulevard contributes once. Closing it can leave local crossings intact. Two impermeable neighbourhoods can still have a busy boulevard between them.

Compile two distinct properties from the infrastructure.

1. **Crossing a face.** How easily can vehicles cross this boundary in each direction? The two neighbouring cells share the crossing. Every departure across it is one arrival in the neighbour. Keep opposite directions separate.
2. **Moving inside a cell.** Given the entry face, which exits can be reached, how quickly, and which movements compete? Four faces give twelve possible through movements when U-turns are excluded. Trips beginning or ending locally can have different permissions. A destination with two entrances need not provide a public shortcut.

Keep highways separate. Ramps can eventually exchange trips with the surface grid. Changes to demand can reuse the compiled street geometry.

## What flows between cells

The inspiration from flow in anisotropic porous media is that a place can transmit movement more easily along one axis than another. An important difference for traffic is that travellers have destinations. One hundred trips in each direction produce zero net flow and two hundred actual crossings. A single net balance would hide them.

For the first experiment, group trips with interchangeable destinations. Each cell has four entry states and a local departure state. No through movement can enter the local departure state. The [small standalone solver](../tools/surface-flow/Surface.cs) uses three passes for each destination group.

1. **Find a direction.** Starting at the destination, calculate the least remaining travel time for every reachable entry state using a reverse shortest-path search. Permit onward flow only to states with strictly less remaining time. This also allows a geographical detour around a barrier.
2. **Estimate resistance.** Moving outwards from the destination, give each crossing a resistance equal to its crossing time divided by its relative permeability. Add resistances along a single path. At a fork, compare the branches up to the first face that all paths must cross. Weight each branch by the reciprocal of its resistance. Combine the branches in parallel by taking the reciprocal of the sum of their weights. Add the common stretch once for decisions farther upstream.
3. **Send trips.** Start with the greatest remaining times. Divide the incoming trips among downhill exits in proportion to their weights. The neighbour receives the same amount on the opposite face. Count arrivals and report unreachable demand separately.

Only a time estimate, a resistance estimate and a directed trip count need to cross each face for a group. No route list is stored for each pair of development blocks. The time estimate guides flow and is a lower bound on travel time when trips use multiple routes. The resistance is a relative weight, with no hard vehicle limit in this experiment.

## What the first test revealed

Send 120 units from the northwest corner to the southeast corner of one development block. The two alternatives take equal time. Reduce the permeability of the second crossing on the eastern route to one tenth.

```text
    Start ────── 1 ──────┐
      │                  │
      1                 0.1
      │                  │
      └───────── 1 ─── Finish
```

| Test | Using only the first crossing, east / south | Including downstream resistance, east / south |
|---|---:|---:|
| All four crossings equal | 60 / 60 | 60 / 60 |
| Both east–west crossings three times as permeable | 90 / 30 | 60 / 60 |
| Eastern route restricted at its second crossing | 60 / 60 | 18.5 / 101.5 |
| Eastern route closed or its turn forbidden | 0 / 120 | 0 / 120 |

The second row is useful. Each route crosses one fast axis and one slow axis, in opposite order. The first crossing alone gives a misleading preference. With two equally near destinations, one east and one south, rotating the same anisotropic pattern correctly reverses a 90 / 30 split to 30 / 90 under the assumed rule.

The restricted routes have total resistances of 11 and 2. Their inverse weights give the first route 2/13 of the trips. This verifies the arithmetic. Whether real drivers would split this way remains an empirical question.

### What happens when the routes merge?

Extend both routes over the same bridge after the finish point above. With fixed travel times and demand, changing that bridge alone should leave the relative choice between the two branches unchanged.

The first attempt included the bridge in both alternatives. Increasing its permeability from 0.1 to 1 changed the eastern branch's flow from 43.6 to 24.0. Both answers were biased. Counting the shared stretch once gives **18.5 in both cases**, and all 120 units cross the bridge. The experiment now checks this automatically. A bridge improvement can still affect a choice made farther upstream where a genuine alternative bypasses the bridge.

## Scale check on the LA footprint

See the [LA inspection map and conversion plan](la-surface-playground.md) for a visual comparison of the baseline, a boulevard edit, a shifted target and an independent connectivity check.

The local LA 2019 save supplied 12,726 development block locations touching 15,568 circulation cells. Give every placement one synthetic unit split equally between its four corners. Use the four corners of the placement with the most imported jobs, at grid position (101, 126), as a single destination group.

All placed blocks use identical local permeability. A face bordering at least one placement receives one unit for the boulevard plus one for each adjacent placement. Crossing times are uniform. The test omits separate surface links across gaps, highways, real layout assignments and congestion. It measures the cost of the field calculation on the opening footprint.

| Measure | Local .NET 8 Release run with shared outlets |
|---|---:|
| Synthetic units supplied | 12,726 |
| Arrived | 10,120 |
| Unreachable in this simplified footprint | 2,606 |
| Unaccounted for | 0 |
| One destination field and flow pass, first batch of 11 warm runs | Median 37.3 ms, range 29.4–53.9 ms |
| Same executable and input, second batch of 11 warm runs | Median 117.2 ms, range 82.1–160.4 ms |

An independent flood fill checked the reachable total. The gaps reflect the stripped-down test network. Both batches produced identical counts, but the timing varied substantially. These figures cannot establish actual LA accessibility or full turn time. The timing excludes loading and compilation. Each additional destination group or congestion update requires more work.

Run the [checks](../tools/surface-flow/Program.cs) from the project root. Omit the final path to run only the small synthetic cases.

```powershell
& 'C:/Program Files/dotnet/dotnet.exe' run -c Release --project tools/surface-flow -- data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
```

## Why the traffic map forms a cross

**16 December 2026.** On an open grid, a trip starting five cells right and twenty below its closest target needs five leftward and twenty upward crossings. Both directions initially save exactly one step. The solver divides traffic by branch resistance. Far from the target both branches have many outlets, so their estimated resistances can be similar even when the remaining horizontal and vertical distances are very different.

The current rule sends **49.4% left on the first step** in that example. Keep making near-even splits and much of the flow finishes the five horizontal crossings early. Once on the target column, a lateral step would fail the strictly decreasing remaining-time test. All that traffic continues straight up. The same process from different origins feeds the same line. Uniform times and a single destination make this especially visible. The model has no delay that grows with flow.

### A control that keeps every trip length unchanged

Keep the four faces, target, origins, costs and permitted movements fixed. Give every complete shortest route from each origin equal weight. On the open grid, 20% of the 53,130 shortest routes start left because five of the 25 moves must be leftward. With ten steps still to go, the current rule has already put 71.4% of this origin's traffic on the destination column. Equal route weights put 5.7% there. Neither experiment takes a detour.

The [diagnostic](../tools/surface-flow/AxisStudy.cs) counts routes without listing them. Each target has one completion. Working outward, sum the counts of neighbours one step closer. Working inward, split in proportion to those counts. The ratios telescope, giving each complete shortest route from an origin the same share. This comparison applies to the present unit-time fixtures with all turns open. It leaves out differences in permeability and can overvalue corridors with many nearly identical paths. It is an experimental control, unsuitable as a direct replacement for the street model.

### How much concentration does the network require?

Measure traffic as it enters cells exactly 20 crossings from the destination. Each trip starting farther out is counted once. The axes include both target rows and both target columns because the destination occupies four cells. For each origin, also check whether **every** shortest route must be on those axes at this distance. That gives the minimum possible share in this experiment, with no capacity constraints. The minimum can differ at each distance.

| Network | Local split only | Current downstream split | Equal complete shortest routes | Forced minimum |
|---|---:|---:|---:|---:|
| Uniform 102 × 102 grid | 44.4% | 33.5% | 4.7% | 2.5% |
| LA footprint | 47.6% | 39.2% | 8.4% | 2.9% |
| LA footprint with identical permeability everywhere | 47.7% | 39.3% | 8.4% | 2.9% |

On LA the axes account for eight of the 81 reachable cells at that distance. They receive 3,624 of 9,244 incoming synthetic units under the current rule and 773 under equal route weights. Including downstream resistance already softens the effect compared with using local permeability alone. The concentration persists on a completely open grid and changes little when LA's boundary permeability is equalised.

Run from the repository root to reproduce the measurements and write per-cell volumes to `tools/surface-flow/out/axes.csv`.

```powershell
& 'C:/Program Files/dotnet/dotnet.exe' run -c Release --project tools/surface-flow -- data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json --axes
```

The checks cover the step decrease on every used face, arrival totals, total crossings, ring totals and the single-origin route count. The LA test uses the same synthetic opening footprint as the inspector. No disconnected origins contribute to a measured ring.

**Next test.** On homogeneous ground, use the remaining distance along each axis as the starting direction preference. Test how permeability and travel time should alter it. Compare an open grid, a barrier that forces a turn away from the destination and two competing corridors with a single boulevard edit. Require the model to respond to the edit and to preserve a genuine bottleneck. A smoother heatmap alone cannot validate behaviour.

## Where this could mislead the player

- **Partially shared routes.** The bridge check handles an outlet that every alternative must cross. If two out of three routes share a bottleneck, the approximation can still overstate their combined permeability.
- **Detours.** A viable route that initially increases the remaining travel time is excluded. Congestion could make that route attractive. The experiment has no feedback from traffic volume to crossing time yet.
- **Mixing across the face.** Aggregation can connect local streets on opposite sides of a barrier, or allow slow streets to benefit from a fast boulevard's travel time. Test staggered connections before introducing extra interfaces.
- **Destination choice.** A field for each workplace would give up much of the scale advantage. Grouping destinations too broadly could hide opposing movements and competition for jobs.

The next useful comparison is a fixed set of trips with two competing corridors. Increase traffic on one corridor and test whether a small delay rule shifts trips to the other. Compare the effects of widening one branch and widening a shared outlet on travel times as well as traffic counts. Defer extra detail until it changes the interpretation of a player decision.
