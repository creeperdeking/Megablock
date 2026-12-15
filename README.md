# Megablock

The current build provides map, block, road and zone editors. Blocks placed on the map start undeveloped and appear faded. They add no residents, homes or jobs. New maps start in 1860. Save manually with Ctrl+S.

Run with `bash ./play.sh`. The first simulation is archived locally on `codex/simulation-first-attempt` at `b4251c1`. Its working files and results are in the ignored folder `Simulation 1st attempt archive/`.

## Editor data

- **Zone designs** set use, maximum floors, coverage and usable floor area. For residential designs, enter the number of dwellings and usable area per dwelling.
- **Block templates** store the street layout and zoning. The editor previews gross floor area using the covered share of each lot and counts curb spaces along parking lanes. Areas without a linked design are reported separately.
- **City maps** store placements and infrastructure. Only imported placements supply resident, home and job counts. The editor reads city format 3.
- **Road connections** retain direction, lanes, speed limits and ramp ratings. The LA import checks compare widths with nominal ramp ratings. The game has no traffic or employment simulation.

## Los Angeles 2019

Imported blocks keep source counts of residents, homes and jobs independently of the drawing. Placing the same design elsewhere does not copy those counts. The age pyramid remains available in the [separate web app](tools/age-pyramid/).

See the [map creation guide](tools/la-preview/README.md) to rebuild the half-block highway network, reproduce the placement study, or continue from the 17-design preview without editing a live save.
