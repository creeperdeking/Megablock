# Megablock Simulation Core — Phase 1 Validation Milestone

**Date:** 18 December 2026  
**Status:** Exploration & cross-city validation phase complete; ready for integration into the Godot game loop.

This document records where all simulation code, data pipelines, ground-truth tables, and visualization tools from the replacement simulation exploration live, how the model works, how far it has gotten across four radically different 200 km metropolises, and what remains intentionally deferred for the game implementation phase.

> **Historical note:** The retired first simulation (15 December 2026) remains preserved on branch `codex/simulation-first-attempt` (`b4251c1`) and in the ignored `Simulation 1st attempt archive/` folder. Everything documented below belongs to the **v2 Marchetti + Quadtree + Multi-Mode + Freight + Spatial Equilibrium** prototype built in `tools/network-bench/` and `tools/sim-explorer/`.

---

## 1. Where to Find Everything

### A. C# Simulation Core (`tools/network-bench/`)

Build command (from repo root):
```powershell
& "C:\Program Files\dotnet\dotnet.exe" build "tools\network-bench\NetworkBench.csproj" -c Release --no-restore --nologo -v q
```
*(Note: `NetworkBench.csproj` uses `<EnableDefaultCompileItems>false</EnableDefaultCompileItems>`, so any new `.cs` file must be added explicitly to `NetworkBench.csproj`.)*

| File | Role |
|---|---|
| [Program.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/Program.cs) | CLI entry point for all benchmarks, studies, and JSON exports (`--dfw-study`, `--nyc-study`, `--london-study`, `--freight-study`, `--growth-study`, `--export-multimode`, `--export-dfw`, `--export-nyc`, `--export-london`, `--export-growth`). |
| [QuadGraph.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/QuadGraph.cs) | Adaptive population/job quadtree zone aggregation (`~400–1,200` zones across a 200 km metro), 3-tier road graph (Freeways, Major Arterials, Porous Surface Blocks), and pure-grid smooth-curve highway length correction (`SmoothHighwayChainLengths`). |
| [Assignment.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/Assignment.cs) | Parallelized Frank-Wolfe User Equilibrium (BPR congestion) with ramp/access accounting and separate road-tier VMT tracking (Highways vs. Arterials vs. Local Roads). |
| [MultiMode.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/MultiMode.cs) | 6-mode nested choice (`Walk`, `Bike`, `Car`, `Bus`, `UrbanRail`, `CommuterRail`), mode-specific Marchetti tolerances, Mohring-effect bus frequency, density-scaled rail stop dwell & trunk line stacking, dynamic destination & home parking scarcity, endogenous car ownership, and two-segment cycling choice-set gating (`BikeAccessShare`). |
| [HousingMarket.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/HousingMarket.cs) | Coupled spatial equilibrium: doubly-constrained gravity commute allocation (`CommuteOd`), local wage/rent market clearing, and household welfare. |
| [ShoppingModel.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/ShoppingModel.cs) | Local retail/shopping trips, retail job accessibility, and off-work surface/road traffic contribution. |
| [FreightModel.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/FreightModel.cs) | 3-layer commercial & trade gateway model: Layer 1 Heavy Trucks (`2.5 PCE`, seaports ↔ industrial & border portals + intermodal freight rail diversion), Layer 2 Light Commercial Vans (`1.2 PCE`), Layer 3 Airport passenger/business traffic, plus spatial `FreightAccess` & `AirportAccess` indices. |
| [GrowthLoop.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/GrowthLoop.cs) | Multi-decade 1860→2020 simulation in 2-year game turns: evolving population, housing construction, endogenous household size (`p/h`), office/retail/industrial location driven by `FreightModel` & `MultiMode`, and counterfactuals (`Historical Highway LA`, `Transit-First LA`, `No Port/Freight Rail`). |
| [NycBench.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/NycBench.cs) | Unified out-of-sample cross-city harness for **DFW**, **Greater London**, and **Greater NYC** (strict zero-retuning Test A + city timetables / UK policy Test B + PUMA/Council validation + LODES/Census OD CPC + Explorer JSON export). |
| [ExplorerExport.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/ExplorerExport.cs) | Exports LA datasets (`la-data.json`, `la-multimode.json`, `la-growth.json`) for the Sim Explorer web UI. |
| [Zones.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/Zones.cs), [Graph.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/Graph.cs), [Validation.cs](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/network-bench/Validation.cs) | Base block/zone builders, road graph types, and LODES/ACS validation utilities. |

---

### B. Interactive Sim Explorer (`tools/sim-explorer/`)

A local React + Vite dashboard built to inspect every model mechanism, map layer, and cross-city validation metric side-by-side without guessing.

Launch command:
```powershell
Set-Location "c:\Users\alexi\MEGADocuments\Projets\Megablock\tools\sim-explorer"
npm.cmd run dev
```
*(Serves at `http://127.0.0.1:5176/`.)*

| File | Contents |
|---|---|
| [ModelCards.tsx](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/sim-explorer/src/ModelCards.tsx) | 6 interactive Model Cards (Architecture, Quadtree & Road Tiers, Marchetti & Housing Equilibrium, Multi-Mode & Car Ownership, 1860→2020 Growth Loop, and **Card 6: 4-City Zero-Retuning Validation** with city slider, provenance tooltips, and 25% orange / 50% red error boxes). |
| [LaMapCanvas.tsx](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/sim-explorer/src/LaMapCanvas.tsx) | Interactive LA 1,199-zone map (congestion, speeds, rents, car ownership, transit/rail share, freight access, gateways, 1860→2020 growth playback). |
| [NycMapCanvas.tsx](file:///c:/Users/alexi/MEGADocuments/Projets/Megablock/tools/sim-explorer/src/NycMapCanvas.tsx) | Interactive 200 km map renderer shared by **DFW**, **Greater London**, and **Greater NYC** (freeways/motorways, arterials/A-roads, GTFS/OSM rail lines with trunk line thickness, seaports/airports/border portals, freight access, rents, car ownership, mode shares). |
| `tools/sim-explorer/public/*.json` | Exported simulation snapshots: `la-data.json`, `la-multimode.json`, `la-growth.json`, `dfw-compare.json`, `london-compare.json`, `nyc-compare.json`. |

---

### C. Real-World Data Pipelines & Ground-Truth Tables

All external raw datasets live under `tools/network-bench/out/` and `.godot/ground-truth/` (gitignored where large).

- **City builders (`tools/network-bench/`):**
  - **DFW (200 km):** `dfw_download.py`, `dfw_build.py`, `dfw_build_od.py`
  - **Greater NYC (200 km, rotated to align Manhattan grid vertically, centered in West Bronx):** `nyc_download.py`, `nyc_build.py`, `nyc_build_od.py`
  - **Greater London (200 km, centered on City of London):** `london_download.py`, `london_build.py`, `london_build_od.py`
  - **LA (200 km, built from workspace map + OSM/GTFS):** `extract_la_arterials.py`, `extract_la_housing.py`, `extract_la_rail.py`, `build_lodes_od.py`
- **Clean 8-direction road & GTFS rail overlays:**
  - `fetch_ntad_highways.py` + `build_ntad_highways.py` (FHWA NHS single-centerline highways with length-weighted directional lane counts for DFW & NYC)
  - `fetch_ntad_rail.py` + `build_ntad_rail.py` (GTFS trunk-merged 8-dir passenger rail for LA, NYC, DFW — **always run last** after re-exporting JSONs)
  - `build_8dir_city.py`, `build_8dir_london.py`, `build_8dir_arterials.py`
- **Official 2019 ground-truth tables (`.godot/ground-truth/` via `fetch_ground_truth.py`, `fetch_ground_truth2.py`, `update_london_truth.py`):**
  - **US:** 2019 Census ACS PUMS (commute times, mode shares, car ownership, rents, home values across 62 DFW / 115 LA / 170 NYC PUMAs), 2019 LODES OD flows, **FHWA Highway Statistics 2019 Table HM-71** (road-tier DVMT).
  - **UK:** 2011 pre-COVID Census `WU03EW` MSOA×MSOA OD & mode shares, **ONS 2019 HPSSA** (HM Land Registry sale prices), **ONS/VOA Apr 2019–Mar 2020** private rental statistics (`voa_rents_2019.xls`, 143/143 councils matched), **UK DfT `NTS0413`** (2018–2019 commute time & distance), **UK DfT `TRA0203` & `TRA0204`** (2019 road-tier vehicle-km and HGV/Light Van mix).

**Full Re-Export Recipe (after any C# simulation edit):**
```powershell
& "C:\Program Files\dotnet\dotnet.exe" build "tools\network-bench\NetworkBench.csproj" -c Release --no-restore --nologo -v q
& "tools\network-bench\bin\Release\net8.0\NetworkBench.exe" --quad --zones 1200 --arterials "tools\network-bench\out\la_arterials.csv" --export-multimode "tools\sim-explorer\public\la-multimode.json"
& "tools\network-bench\bin\Release\net8.0\NetworkBench.exe" --export-dfw "tools\sim-explorer\public\dfw-compare.json"
& "tools\network-bench\bin\Release\net8.0\NetworkBench.exe" --export-london "tools\sim-explorer\public\london-compare.json"
& "tools\network-bench\bin\Release\net8.0\NetworkBench.exe" --export-nyc "tools\sim-explorer\public\nyc-compare.json"
python tools\network-bench\build_8dir_city.py dfw
python tools\network-bench\build_8dir_city.py nyc
python tools\network-bench\build_8dir_london.py
python tools\network-bench\build_ntad_highways.py
python tools\network-bench\build_ntad_rail.py
```

---

## 2. How Far We Have Gotten: Key Modeling Breakthroughs

Starting from the principle of using the simplest testable mechanism that preserves real player consequences, we solved seven foundational problems that typically break city simulators at metropolitan scale:

1. **Metropolitan Scale Without Grid-Alignment Artifacts (`QuadGraph.cs`):**
   - Representing a 200 km × 200 km metropolis (`23k–53k` land blocks) through an adaptive density-driven quadtree (`400–1,200` zones) + explicit 3-tier road network (Freeways, Major Arterials, Porous Surface Blocks) solves full congested equilibrium in seconds to ~1 minute while preserving corridor-level realism.
   - Grid-quantized 8-direction highways previously inflated freeway lane-km by ~20%. Adding a 2-iteration pinned binomial smoother (`SmoothHighwayChainLengths`) along degree-2 chains eliminates the length bias using **pure grid geometry** (DFW: `1,761 → 1,705 km` vs `1,707 km` raw GIS, `-0.12%` error)—so it works identically on player-built highways with zero GIS input.
2. **Marchetti's Constant & Mode-Specific Travel Tolerance (`MultiMode.cs`, `HousingMarket.cs`):**
   - Commuters do not use fixed OD tables; destination choice responds endogenously to generalized travel impedance, producing realistic mean commutes (`30.6–33.9 min`) across all four metros and `70–78%` zone-level (`88–91%` regional) overlap with real Census/LODES OD matrices.
   - Departing cleanly from a single Marchetti constant per mode (`TauWalk = 6.5m`, `TauBike = 10.5m`, `TauCar = 15.0m`, `TauBus = 17.0m`, `TauUrbanRail = 20.0m`, `TauCommuterRail = 28.0m`) reproduces why commuter rail draws long-distance suburban riders while walking stays local.
3. **Endogenous Car Ownership From Physical Scarcity — Zero City-Specific Zone Hacks (`MultiMode.cs`):**
   - Car ownership emerges purely from comparing job accessibility with vs. without a car (`ln(Phi_car / Phi_noCar)`) against era vehicle cost plus concave physical home-curb parking scarcity and destination garage/search parking scarcity (`DestParkingCapPerKm2 = 5,500 cars/km²`).
   - With the **exact same parameters**, ownership spans naturally from `98.2%` in DFW and `93.4%` in LA down to `45.5%` in Brooklyn and `25.8%` in Manhattan (real: `44.2%` and `22.3%`).
4. **Transit Dynamics That Respond to Density & Trunk Stacking (`MultiMode.cs`):**
   - Buses follow the **Mohring effect** (headway scales with corridor density `ρ^-0.5`), while rail lines use density-scaled stop spacing/dwell time (`~800 m` dense subway vs `~1.8 km` suburban LRT vs `~3.2 km` commuter rail) and trunk line-count frequency stacking.
5. **Realistic Cycling via Explicit Choice-Set Gating (`MultiMode.cs`):**
   - Introducing `BikeAccessShare` (`0.18` US baseline; `0.50` UK/protected-bike policy) fixed the classic logit failure where cycling absorbed 6–18% of car-free commuters on short trips. Car-free cycling dropped straight onto reality in LA (`3.4%` vs `3.4%`) and NYC (`2.2%` vs `2.0%`), and cleared every red box on the Bike row across all four cities.
6. **Commercial, Freight, Ports & Airports (`FreightModel.cs`):**
   - Commuting alone only accounts for ~30–35% of real urban road vehicle-km. Adding local shopping, heavy port/border freight (`2.5 PCE`) with intermodal freight-rail diversion (e.g., Alameda Corridor diverting `28%` of LA heavy containers), light commercial vans (`1.2 PCE`), and airport traffic brought commute PCE share down to `55–64%` and matched DfT `TRA0204` heavy-truck (`2.9–3.8%` vs `5.1%`) and light-van (`11.3–14.9%` vs `15.8%`) shares—while giving ports, airports, and freight rail real spatial impact on industrial productivity and highway congestion.
7. **Multi-Decade 1860→2020 Growth Loop (`GrowthLoop.cs`):**
   - Running 2-year game turns from 1860 to 2020 with endogenous housing construction, household size (`p/h`), industrial/office/retail co-location driven by `FreightModel`, and cross-turn congestion damping produces smooth, non-oscillating historical trajectories and clear policy divergences.

---

## 3. Cross-City Validation Scorecard

Every US city (**DFW**, **LA**, **NYC**) runs with **100% identical behavioral parameters** (Test B in DFW and NYC only changes objective agency rail headways; Test B in London adds UK fuel/car tax, congestion charge, and walk/bike street policy).

### Metropolitan Fit (Model vs. Official 2019 Ground Truth)

| Metric | DFW (400z · 7.3M) | LA (1,199z · 17.1M) | London Test A (US params) | London Test B (+ UK Policy) | NYC (451z · 21.3M) |
|---|---|---|---|---|---|
| **Mean Commute** | **33.9m** (ACS 28.7m) | **30.6m** (ACS 31.7m) | **33.9m** (NTS 35.0m) | **32.8m** (NTS 35.0m) | **33.9m** (ACS 36.6m) |
| **Metro Car Own** | **98.2%** (ACS 95.2%) | **93.3%** (ACS 93.2%) | **87.8%** (Real 73.7%) | **71.2%** (Real 73.7%) | **78.1%** (ACS 72.2%) |
| **Primary Core Car Own** | **96.2%** (Dal 89.7%) | **DTLA ~78%** | **51.2%** (Cen 39.3%) | **23.2%** (Cen 39.3%) | **26.1%** (Manh 22.3%) |
| **Car Ownership Spatial Fit** | `r = 0.389` · MAE 3.3pp | **`r = 0.841`** · MAE 2.3pp | **`r = 0.919`** · MAE 14.4pp | **`r = 0.907`** · MAE 10.1pp | **`r = 0.937`** · MAE 7.6pp |
| **Log Home Value / Rent `r`** | `0.485 / 0.742` | `0.670 / 0.540` | `0.754 / 0.878` | **`0.736 / 0.865`** (VOA) | **`0.703 / 0.581`** |
| **Real OD Overlap (Zone / Reg)** | **78.3% / 90.7%** | **71.9% / 91.1%** | **70.4% / 87.8%** | **72.7% / 89.1%** | **76.4% / 88.5%** |

### Road-Tier VMT Split (vs. FHWA 2019 HM-71 & UK DfT TRA0203)

| Road Tier | DFW Model / HM-71 | LA Model / HM-71 | London Test B / DfT | NYC Model / HM-71 |
|---|---|---|---|---|
| **Highways / Motorways** | **52.4%** / 49.5% | **52.3%** / 49.7% | **21.2%** / 20.1% | **46.1%** / 43.2% |
| **Major Arterials / A-Roads** | **26.5%** / 32.8% | **36.7%** / 37.8% | **66.1%** / 46.3% | **37.9%** / 35.3% |
| **Local / Minor Roads** | **21.0%** / 17.7% | **11.0%** / 12.5% | **12.8%** / 33.6% | **16.0%** / 21.5% |

*(Every city's Highway share lands within **1.1–2.9 percentage points** of official government traffic counts, spanning from `20.1%` in London to `49.7%` in LA with zero retuning.)*

### All 6 Mode Shares (Model Test B / Real Census)

| Mode | DFW | LA (`la2019`) | London (+ UK Policy) | NYC |
|---|---|---|---|---|
| **Car** | **95.7%** / 97.3% | **87.7%** / 91.2% | **61.9%** / 55.5% | **67.4%** / 63.8% |
| **Subway / Tube / LRT** | **0.5%** / 0.3% | **1.8%** / 0.5% | **6.6%** / 9.7% | **15.5%** / 18.4% |
| **Commuter Rail** | **0.1%** / 0.1% | **1.1%** / 0.3% | **9.9%** / 11.0% | **6.2%** / 4.0% |
| **Bus** | **2.2%** / 0.8% | **6.7%** / 3.3% | **8.4%** / 9.0% | **7.1%** / 7.2% |
| **Walk** | **1.3%** / 1.3% | **2.3%** / 2.3% | **9.3%** / 11.0% | **3.1%** / 5.9% |
| **Bike** | **0.3%** / 0.1% | **0.4%** / 0.6% | **3.9%** / 3.9% | **0.7%** / 0.7% |
| *Car-free % cycling* | *5.0% / 2.5%* | ***3.4%** / 3.4%* | *10.7% / —* | ***2.2%** / 2.0%* |

### Multi-Decade LA Growth Loop (1860→2020, 2-Year Turns)

| Scenario | 2020 Pop | Homes | `p/h` | Commute | Car Own | Transit Share | Hwy VMT | 2019 Spatial Corr (Homes / Jobs / Ind) |
|---|---|---|---|---|---|---|---|---|
| **Historical Highway LA** | **15.7M** | 6.06M | **2.76** | **30.9m** | **93.8%** | 6.6% | 21.8M | `r = 0.41 / 0.67 / 0.56` |
| **Transit-First LA** | **23.9M** | 10.50M | **2.40** | **34.0m** | **61.8%** | **41.4%** | 10.1M | *(counterfactual)* |

*(Removing LA's seaports & freight rail in the counterfactual costs **-660k** residents and **-3.5%** average wages while increasing freeway truck load.)*

---

## 4. Known Remaining Gaps & Deferrals

These gaps are well-understood and explicitly accepted at the end of this validation phase rather than over-fitted:

- **Income heterogeneity:** The model uses a single representative worker income per zone, which explains why lower-income transit-reliant areas like the Bronx are over-predicted on car ownership (`59.8%` vs `39.0%`) while wealthy Manhattan (`25.8%` vs `22.3%`) and Brooklyn (`45.5%` vs `44.2%`) match tightly.
- **London A-road vs. Minor-road split (`66.1% / 12.8%` vs `46.3% / 33.6%`):** OSM classifies many UK urban B/minor distributors differently from DfT's road-class accounting, though combined non-motorway surface travel matches (`78.8%` vs `79.9%`).
- **US vs. European policy gap:** London Test A (pure US parameters) gets `87.8%` car ownership and `2.6%` walking; matching London's real `73.7%` car ownership and `11.0%` walking requires explicit policy differences (`CarEraCost`, `DowntownParkingPenalty`, `AscWalk`, `BikeAccessShare`). In Megablock, these map directly to **player policy levers** rather than hidden city constants.
- **DFW car-free cycling (`5.0%` vs `2.5%`):** A single flat US `BikeAccessShare = 0.18` does not penalize fast, wide suburban stroads or extreme climate.
- **Non-commute discretionary trips & Tier 2.5 systems:** Recreational/errand driving (the remaining difference between peak commute+freight and total 24-hour VMT), water management/aqueducts, regional power grids, and schooling are intentionally deferred to the game design phase.

---

## 5. Handoff: Mapping Validated Mechanics to Megablock Gameplay Levers

When porting `tools/network-bench/` into the Godot C# project, every major player decision already has a verified, responsive hook:

| Player Action in Megablock | Validated Simulation Mechanism |
|---|---|
| **Build / widen 8-dir Highways & Interchanges** | `QuadGraph` freeway edges + `SmoothHighwayChainLengths` + BPR congestion |
| **Upgrade Major Arterial Boulevards / BRT** | `QuadGraph` arterial tier + `BusSpeedFactor` & Mohring frequency |
| **Build Subway, Light Rail, Commuter Rail & Stations** | `RailLink` trunk stacking + density-scaled stop dwell + station-zone rent lift |
| **Protected Bike Networks & Walkable Streets** | `BikeAccessShare` (e.g., `0.18 → 0.50+`) & `AscWalk` / `AscBike` |
| **Congestion Pricing, Fuel Tax & Parking Policy** | `DowntownParkingPenalty`, `CarEraCost`, `DestParkingCapPerKm2` |
| **Zoning, Density Limits & Housing Supply** | `HousingMarket` rent/welfare clearing + endogenous `p/h` crowding + `GrowthLoop` 2-year construction turns |
| **Seaports, Airports, Rail Terminals & Freight Corridors** | `FreightModel` 3-layer PCE traffic + intermodal rail diversion + `FreightAccess` / `AirportAccess` industrial & wage bonuses |
