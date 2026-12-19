# Infrastructure Visual Standard

**Status:** Active standard for both the Godot game (`src/View/`, `src/App/`) and the Sim Explorer web app (`tools/sim-explorer/src/`).  
**Rule:** Any map renderer, toolbar swatch, or legend showing transport infrastructure must use these exact hex colors and geometric representations so Godot and the web app look 1-to-1 identical.

---

## Core Transport Infrastructure

| Infrastructure | Model Mapping | Color | Hex | Representation |
|---|---|---|---|---|
| **Highway** | `InfrastructureKind.Highway` | Burnt orange | `#D26121` | Thick double line (two parallel carriageways with thin center divider) |
| **Boulevard** | `InfrastructureKind.SurfaceRoad` (`≥ 2` lanes/dir, major arterials) | Golden yellow | `#E3AD43` | Medium solid line (with subtle dark casing for legibility on light blocks) |
| **Commuter rail** | `RailMode.CommuterRail` | Purple | `#7546AC` | Thick solid line, **square** stations |
| **Metro** | `RailMode.Subway` | Blue | `#1264B0` | Medium solid line, **circular** stations |
| **Light rail** | `RailMode.LightRail` | Teal | `#00846C` | Thin solid line, **small circular** stops |
| **Freight rail** | `RailMode.FreightRail` | Charcoal | `#535964` | Thin line **with crossbars** (sleepers/ties) |

---

## Stations, Grade Modifiers & Street Features

| Feature | Status | Representation |
|---|---|---|
| **Interchange station** | Active (`RailStation.IsHub`) | Large white circle (`#FFFFFF`) with dark outline |
| **Local streets** | Active (`PerimeterRoad` / 1-lane local surface roads) | Thin white or pale gray lines (`#E2E6EC`) |
| **Future construction / Preview** | Active (live trace previews & planned works) | Original color at **40% opacity** |
| **Underground section** | Reserved (grade attribute) | Dashed line in the original color |
| **Elevated section** | Reserved (grade attribute) | Subtle drop shadow |
| **Bridge** | Reserved (water/valley crossings) | Thin white outer borders |
| **Pedestrian streets** | Reserved (street type) | Dotted gray lines |
| **Bicycle infrastructure** | Reserved (bike network layer) | Lime green lines (`#7AD63B`) |
| **Ferry routes** | Reserved (water transit) | Dashed cyan lines (`#22C7E5`) |

---

## Implementation Notes

- **Highway double line:** Render as two parallel `#D26121` strokes separated by a narrow centerline gap (or a wide `#D26121` stroke split by a thin dark/cream center divider) so highways read immediately as dual-carriageway freeways distinct from single-line golden boulevards.
- **Rail width & hierarchy:** Line thickness decreases monotonically `Commuter rail > Metro > Light rail ≈ Freight rail`. Only **Freight rail** draws perpendicular crossbars; passenger rail modes use clean solid lines (and scale slightly with `LineCount` for multi-line trunks).
- **Station shapes:** Commuter rail = square (`#7546AC`), Metro = circular (`#1264B0`), Light rail = small circular (`#00846C`), Interchange / multi-line hub = large white circle (`#FFFFFF`) with dark outline (`#101C2B`).
- **Traffic V/C overlay:** When the `Traffic V/C` diagnostic overlay is active, road segments switch from their base infrastructure colors to the congestion `v/c` ramp; otherwise they always use this standard palette.
