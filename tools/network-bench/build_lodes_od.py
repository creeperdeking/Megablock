"""Aggregate real 2019 California LODES OD flows into NetworkBench's adaptive zones."""
import csv
import gzip
import json
import sys
from pathlib import Path
import numpy as np
import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
INPUTS = ROOT / ".godot" / "la-inputs"
OUT = Path(__file__).resolve().parent / "out"


def main():
    zones_csv = Path(sys.argv[1]) if len(sys.argv) > 1 else OUT / "block_zones.csv"
    out_bin = Path(sys.argv[2]) if len(sys.argv) > 2 else OUT / "lodes_od.bin"

    # 1. Load block -> zone mapping exported by NetworkBench
    grid_zone = np.full((256, 256), -1, dtype=np.int32)
    max_z = -1
    with open(zones_csv, newline="") as f:
        for row in csv.DictReader(f):
            bx, by, zid = int(row["bx"]), int(row["by"]), int(row["zone"])
            grid_zone[by, bx] = zid
            if zid > max_z:
                max_z = zid
    num_zones = max_z + 1
    placed_y, placed_x = np.nonzero(grid_zone >= 0)
    print(f"Loaded {len(placed_x):,} mainland placed blocks across {num_zones} zones.", flush=True)

    # Also build a 1-block nearest fallback for unplaced fringe tiles inside [0,256)^2
    near_zone = grid_zone.copy()
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            if dx == 0 and dy == 0:
                continue
            ys = slice(max(0, -dy), min(256, 256 - dy))
            xs = slice(max(0, -dx), min(256, 256 - dx))
            yt = slice(max(0, dy), min(256, 256 + dy))
            xt = slice(max(0, dx), min(256, 256 + dx))
            mask = (near_zone[yt, xt] < 0) & (grid_zone[ys, xs] >= 0)
            near_zone[yt, xt][mask] = grid_zone[ys, xs][mask]

    # 2. Project 2020 California census block centroids from ca_xwalk.csv.gz onto the rotated 256x256 grid
    g = json.load(open(ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"))
    center_lon, center_lat = g["centerLon"], g["centerLat"]
    lon_scale, lat_scale = g["lonScale"], g["latScale"]
    col_e, col_n = g["colEast"], g["colNorth"]
    row_e, row_n = g["rowEast"], g["rowNorth"]

    print("Reading ca_xwalk.csv.gz...", flush=True)
    xwalk = pd.read_csv(
        INPUTS / "ca_xwalk.csv.gz",
        usecols=["tabblk2020", "blklatdd", "blklondd"],
        dtype={"tabblk2020": np.int64, "blklatdd": np.float64, "blklondd": np.float64},
    )
    e = (xwalk["blklondd"].to_numpy() - center_lon) * lon_scale
    n = (xwalk["blklatdd"].to_numpy() - center_lat) * lat_scale
    col = np.floor(128.0 + (e * col_e + n * col_n) / (768.0 ** 2)).astype(np.int32)
    row = np.floor(128.0 + (e * row_e + n * row_n) / (768.0 ** 2)).astype(np.int32)

    in_box = (col >= 0) & (col < 256) & (row >= 0) & (row < 256)
    box_codes = xwalk["tabblk2020"].to_numpy()[in_box]
    box_zones = near_zone[row[in_box], col[in_box]]
    valid = box_zones >= 0
    codes = box_codes[valid]
    zids = box_zones[valid]

    order = np.argsort(codes)
    codes = codes[order]
    zids = zids[order]
    print(f"Mapped {len(codes):,} California census blocks to {num_zones} LA zones.", flush=True)

    # 3. Stream ca_od_main_JT01_2019.csv.gz in chunks and accumulate into Z x Z matrix
    od = np.zeros((num_zones, num_zones), dtype=np.float64)
    in_to_in = 0
    in_home_out_work = 0
    out_home_in_work = 0
    total_ca = 0

    def lookup(arr):
        idx = np.searchsorted(codes, arr)
        idx_clipped = np.minimum(idx, len(codes) - 1)
        hit = codes[idx_clipped] == arr
        res = np.full(len(arr), -1, dtype=np.int32)
        res[hit] = zids[idx_clipped[hit]]
        return res

    print("Streaming ca_od_main_JT01_2019.csv.gz...", flush=True)
    for chunk in pd.read_csv(
        INPUTS / "ca_od_main_JT01_2019.csv.gz",
        usecols=["w_geocode", "h_geocode", "S000"],
        dtype={"w_geocode": np.int64, "h_geocode": np.int64, "S000": np.int32},
        chunksize=2_000_000,
    ):
        s = chunk["S000"].to_numpy()
        total_ca += int(s.sum())
        hz = lookup(chunk["h_geocode"].to_numpy())
        wz = lookup(chunk["w_geocode"].to_numpy())
        hi = hz >= 0
        wi = wz >= 0
        both = hi & wi
        in_to_in += int(s[both].sum())
        in_home_out_work += int(s[hi & ~wi].sum())
        out_home_in_work += int(s[~hi & wi].sum())
        if np.any(both):
            flat = hz[both].astype(np.int64) * num_zones + wz[both].astype(np.int64)
            od += np.bincount(flat, weights=s[both], minlength=num_zones * num_zones).reshape(num_zones, num_zones)

    out_bin.parent.mkdir(parents=True, exist_ok=True)
    od.tofile(out_bin)
    print(f"Done! California primary jobs in LODES OD: {total_ca:,}")
    print(f"  In-LA home -> In-LA work:  {in_to_in:,} ({100.0 * in_to_in / max(1, in_to_in + in_home_out_work):.1f}% of LA residents' jobs)")
    print(f"  In-LA home -> Outside LA:  {in_home_out_work:,} ({100.0 * in_home_out_work / max(1, in_to_in + in_home_out_work):.1f}%)")
    print(f"  Outside LA -> In-LA work:  {out_home_in_work:,} ({100.0 * out_home_in_work / max(1, in_to_in + out_home_in_work):.1f}% of LA jobs)")
    print(f"  Intra-zone share (real):   {100.0 * np.trace(od) / max(1, od.sum()):.2f}%")
    print(f"Wrote {out_bin} ({out_bin.stat().st_size:,} bytes)")


if __name__ == "__main__":
    main()
