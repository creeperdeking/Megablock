# Elevation map

The county map is colored and contoured from elevation samples taken off Mapzen terrarium tiles. The samples are not an average of the old block picture. Each one is the elevation at that point on the ground.

## The frame

The map is 256 by 256 blocks. A block is 256 cells, and a cell is 3 m, so a block is 768 m on a side. The whole map is about 197 km by 197 km.

The rectangle is rotated −49° and sits on the southern California coast. Its south edge is 33.34° and its west edge is −119.32°. The center of that rectangle is then shifted +8 columns and +18 rows, which is the frame stored in `tools/age-pyramid/src/metroGrid.json`. Rows increase down the screen. That shift is the same ground the earlier mirrored frame reached by moving −18 rows. The file also stores the meters-per-degree scales and the east/north step of one column and one row, so later sampling uses the same frame instead of recomputing it.

A point on the map is a fractional block position `(fx, fy)`, with `(0, 0)` at the top-left corner and `(256, 256)` at the bottom-right corner. Columns point 41° east of north and rows point 41° east of south. Its offset from the map center, in blocks, is turned into east and north meters with the stored column and row vectors, then into latitude and longitude by dividing by the scales.

## The online source

Elevations come from terrarium PNG tiles at zoom 9:

`https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{z}/{x}/{y}.png`

Downloaded tiles are kept in `tools/age-pyramid/data/metro/tiles/`. A tile covers the map corners plus a small margin, and any missing tile is fetched before sampling.

A pixel stores elevation in meters as

`red × 256 + green + blue / 256 − 32768`.

The sample at a latitude and longitude is a bilinear blend of the four surrounding pixels. The result is rounded to the nearest meter.

## The first grid

`tools/age-pyramid/data/metro/build-elevation.mjs` samples one point at the center of every block, 256 by 256 points, 768 m apart. Those values are written as 16-bit integers into `data/terrain/elevation.bin`, and `export-terrain.mjs` paints them into `data/terrain/elevation.png`. That picture is one color per block, stretched across the city. It is the coarse map the half-block grid replaced.

## The half-block samples

`tools/age-pyramid/data/metro/resample-half.mjs` samples the same tiles again on a lattice of half a block, 384 m. The grid is 513 by 513 points, because it includes both edges of the map. Index `(i, j)` is the point `(i / 2, j / 2)` blocks from the top-left corner:

- an odd column and an odd row is the center of a block
- an odd column and an even row, or the reverse, is the middle of a side
- an even column and an even row is a corner where blocks meet

Corners are sampled at the corner itself. They are on the same 384 m interval, and the mesh needs them so the surface covers the map out to the edges.

Water that touches the border of the map stays water, including its depth. A point below sea level that is enclosed by land is raised to 1 m, so an inland sink is not drawn as sea. On this map that lift touches 32 points. After that, the range is −1198 m to 3482 m.

The script writes the integers to `data/terrain/elevation-half.bin`, 513 × 513 values, 16-bit, row by row from the top left. It also replaces the `halfBlockAltitudes` block in `data/city.json` with the same numbers as 32-bit floats. Checking the new block centers against the old 256 × 256 file, 2 of the 65,536 centers differ by more than a meter, and the largest difference is 8 m.

When the game loads a city, `elevation-half.bin` wins over the copy stored in `city.json`, as long as the file has one sample per half-block point. The next save writes those samples back into the city file. If the half-block file is missing, the game falls back to averaging the coarse block pixels onto the same lattice.

## The colored map

The stretched block picture is no longer the terrain. `TerrainMesh` builds one mesh for the city: a vertex at every sample, and two triangles in each 384 m cell. The vertex color follows the same land and sea ramps as the old picture.

Land, from low to high: sand at 1 m, then olive, forest green, brown, grey, and white toward 3600 m. Sea uses depth below 0 m, from shallow teal to deep blue at 1200 m. Color is blended between the stops, so a slope changes continuously across a triangle instead of stepping once per block.

The mesh sits under the map grid. Contours are drawn above the grid and under placed blocks. Rivers and infrastructure stay above the blocks.

## The contour lines

Contours are marching squares on the same 513 × 513 samples, in `ContourLines`.

Each 384 m cell has four corner altitudes. For every 10 m level that falls between the lowest and highest corner, the cell is classified by which corners are at or above that level. The line crosses an edge where the level sits between the two endpoints, placed by linear interpolation. A flat cell is skipped. When the two diagonals disagree (two opposite corners above the level and the other two below), the split follows the average of the four corners.

Every 50 m, including sea level, is an index line and is drawn darker. The other lines are lighter. `ContourMesh` turns those segments into a line mesh in cell coordinates. Rebuilding the samples rebuilds the contours, because both read the half-block grid.
