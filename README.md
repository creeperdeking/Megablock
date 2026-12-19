# Megablock

The game opens on the metropolitan map. Choose an existing block from the sidebar and paint it onto the map. New placements appear faded and start without residents, homes or jobs. Press Esc to return to Select. New maps start in 1860. Save manually with Ctrl+S.

Run with `bash ./play.sh`. The [design note on zoning, street patterns and developer decisions](thinking%20about%20cities/block-composition.md) describes the intended replacement for detailed block creation.

The [surface traffic experiment](thinking%20about%20cities/surface-flow.md) tests the offset circulation grid separately from the editor. It uses synthetic trips and can read the LA map footprint without modifying the save.

Use the [LA inspection map and conversion plan](thinking%20about%20cities/la-surface-playground.md) to compare a boulevard edit, a shifted destination and surface connectivity with highways excluded.

The [React traffic lab](tools/traffic-lab/README.md) lets you place centres and inspect one-way travel times on a uniform 70 × 70 grid. It runs separately from the editor.

## Editor data

- **Block templates** retain their existing drawings, local street designs and zoning for display. The palette places these templates as complete blocks.
- **Map tools** let you draw surface roads, change lanes along block edges, build highways and configure exits and interchanges. Rail, water and power tools remain on the same toolbar.
- **City maps** store placements and infrastructure. Only imported placements supply resident, home and job counts. The editor reads city format 3.
- **Road connections** retain direction, lanes, speed limits and ramp ratings. The LA import checks compare widths with nominal ramp ratings. The game has no traffic or employment simulation.

## Los Angeles 2019

Imported blocks keep source counts of residents, homes and jobs independently of the drawing. Placing the same design elsewhere does not copy those counts. The age pyramid remains available in the [separate web app](tools/age-pyramid/).

See the [map creation guide](tools/la-preview/README.md) to rebuild the half-block highway network, reproduce the placement study, or continue from the 17-design preview without editing a live save.

## Local checkpoints

- The detailed block, road and zone creation tabs are preserved on `codex/detailed-editors` at `f0b6567`. The local folder `Simulation 1st attempt archive/detailed-editors-f0b6567/` holds the project and a separate snapshot of the local map files.
- The first simulation is archived on `codex/simulation-first-attempt` at `b4251c1`. Its working files and results are in the ignored folder `Simulation 1st attempt archive/`.
