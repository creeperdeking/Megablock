"""Aggregate real NY+NJ+CT 2019 LODES8 OD (main + aux cross-state commutes!) onto NYC quadtree zones."""
import array
import csv
import gzip
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "nyc-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "nyc"
STATES = ["ny", "nj", "ct"]


def main():
    g = json.load(open(OUT_DIR / "nyc_grid.json"))
    clat, clon = g["centerLat"], g["centerLon"]
    theta = math.radians(g["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    bm = g["blockMeters"]

    cell_to_zone = {}
    max_z = -1
    with open(OUT_DIR / "nyc_block_zones.csv") as f:
        for r in csv.DictReader(f):
            z = int(r["zone"])
            cell_to_zone[(int(r["bx"]), int(r["by"]))] = z
            if z > max_z:
                max_z = z
    n_zones = max_z + 1
    print(f"Loaded {len(cell_to_zone):,} block->zone mappings ({n_zones} zones).", flush=True)

    blk_to_zone = {}
    for st in STATES:
        with gzip.open(IN_DIR / f"{st}_xwalk.csv.gz", "rt", encoding="utf-8", errors="ignore") as f:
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
    print(f"Mapped {len(blk_to_zone):,} Census blocks to NYC zones.", flush=True)

    mat = array.array("d", [0.0]) * (n_zones * n_zones)
    tot = 0.0
    for st in STATES:
        for kind in ("main", "aux"):
            path = IN_DIR / f"{st}_od_{kind}_JT01_2019.csv.gz"
            if not path.exists():
                continue
            sub = 0.0
            with gzip.open(path, "rt") as f:
                next(f)  # header: w_geocode,h_geocode,S000,...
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
                    sub += c
            tot += sub
            print(f"  {path.name}: {sub/1e6:.2f}M matched commuters", flush=True)

    out_bin = OUT_DIR / "nyc_lodes_od.bin"
    with open(out_bin, "wb") as f:
        mat.tofile(f)
    print(f"Wrote {out_bin} ({n_zones}x{n_zones}, {tot/1e6:.2f}M total NY+NJ+CT commuters).", flush=True)


if __name__ == "__main__":
    main()
