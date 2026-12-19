"""Aggregate real Texas 2019 LODES8 OD onto DFW quadtree zones."""
import array
import csv
import gzip
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "dfw-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "dfw"


def main():
    g = json.load(open(OUT_DIR / "dfw_grid.json"))
    clat, clon = g["centerLat"], g["centerLon"]
    theta = math.radians(g["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    bm = g["blockMeters"]

    cell_to_zone = {}
    zone_xy_sum = {}
    max_z = -1
    with open(OUT_DIR / "dfw_block_zones.csv") as f:
        for r in csv.DictReader(f):
            bx, by, z = int(r["bx"]), int(r["by"]), int(r["zone"])
            cell_to_zone[(bx, by)] = z
            if z not in zone_xy_sum:
                zone_xy_sum[z] = [0.0, 0.0, 0]
            zone_xy_sum[z][0] += bx
            zone_xy_sum[z][1] += by
            zone_xy_sum[z][2] += 1
            if z > max_z:
                max_z = z
    n_zones = max_z + 1
    zone_c = [(zone_xy_sum[z][0] / zone_xy_sum[z][2], zone_xy_sum[z][1] / zone_xy_sum[z][2]) for z in range(n_zones)]
    print(f"Loaded {len(cell_to_zone):,} block->zone mappings ({n_zones} zones).", flush=True)

    blk_to_zone = {}
    with gzip.open(IN_DIR / "tx_xwalk.csv.gz", "rt", encoding="utf-8", errors="ignore") as f:
        for r in csv.DictReader(f):
            try:
                lat = float(r["blklatdd"])
                lon = float(r["blklondd"])
            except (ValueError, KeyError):
                continue
            e = (lon - clon) * lon_scale
            n = (lat - clat) * lat_scale
            bx = int(128.0 + (e * cx_e + n * cx_n) / bm)
            by = int(128.0 + (e * ry_e + n * ry_n) / bm)
            z = cell_to_zone.get((bx, by))
            if z is not None:
                blk_to_zone[r["tabblk2020"]] = z
    print(f"Mapped {len(blk_to_zone):,} Census blocks to DFW zones.", flush=True)

    mat = array.array("d", [0.0]) * (n_zones * n_zones)
    tot = 0.0
    path = IN_DIR / "tx_od_main_JT01_2019.csv.gz"
    with gzip.open(path, "rt") as f:
        next(f)  # w_geocode,h_geocode,S000,...
        for line in f:
            parts = line.split(",")
            zd = blk_to_zone.get(parts[0])
            if zd is None:
                continue
            zo = blk_to_zone.get(parts[1])
            if zo is None:
                continue
            c = float(parts[2])
            mat[zo * n_zones + zd] += c
            tot += c
    print(f"  {path.name}: {tot/1e6:.2f}M matched DFW commuters", flush=True)

    out_bin = OUT_DIR / "dfw_lodes_od.bin"
    with open(out_bin, "wb") as f:
        mat.tofile(f)
    # Compute exact empirical mean straight-line & ~1.28x road-circuity commute distance (km/day)
    dist_sum = 0.0
    for zo in range(n_zones):
        ox, oy = zone_c[zo]
        row = zo * n_zones
        for zd in range(n_zones):
            c = mat[row + zd]
            if c <= 0:
                continue
            dx, dy = zone_c[zd][0] - ox, zone_c[zd][1] - oy
            d_km = max(1.2, math.hypot(dx, dy) * 0.768)
            dist_sum += c * d_km
    mean_eucl = dist_sum / max(1.0, tot)
    print(f"Wrote {out_bin} ({n_zones}x{n_zones}, {tot/1e6:.2f}M total DFW commuters).", flush=True)
    print(f"  Real LODES mean Euclidean={mean_eucl:.1f} km -> ~{mean_eucl*1.28:.1f} km road one-way (~{mean_eucl*1.28*2:.1f} km/day round-trip).", flush=True)


if __name__ == "__main__":
    main()
