"""Measure exact freeway length & lane-km inflation from 8-dir grid conversion:
1. Original GIS geometry (FHWA NHS / OSM) total km & lane-km
2. Raw 8-dir grid CSV total km & lane-km
3. Purely grid-reconstructed smooth curve length (Laplacian / Chaikin smoothing on degree-2 chains between junctions)
   — works on ANY player-placed 8-dir highway network in the game!
"""
import csv
import json
import math
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BM = 0.768  # km per block


def smooth_chain_length(pts: list[tuple[float, float]], iters: int = 4) -> float:
    """Smooth an interior polyline while pinning its junction endpoints (purely from 8-dir grid coords!)."""
    if len(pts) <= 2:
        return sum(math.hypot(pts[i+1][0]-pts[i][0], pts[i+1][1]-pts[i][1]) for i in range(len(pts)-1))
    cur = list(pts)
    for _ in range(iters):
        nxt = [cur[0]]
        for i in range(1, len(cur) - 1):
            # 1-2-1 binomial filter (converges to smooth B-spline through 8-dir staircase!)
            x = 0.25 * cur[i - 1][0] + 0.5 * cur[i][0] + 0.25 * cur[i + 1][0]
            y = 0.25 * cur[i - 1][1] + 0.5 * cur[i][1] + 0.25 * cur[i + 1][1]
            nxt.append((x, y))
        nxt.append(cur[-1])
        cur = nxt
    return sum(math.hypot(cur[i+1][0]-cur[i][0], cur[i+1][1]-cur[i][1]) for i in range(len(cur)-1))


def analyze_grid_csv(name: str, csv_path: Path):
    adj = defaultdict(list)
    edges = []
    with open(csv_path) as f:
        for r in csv.DictReader(f):
            u = (int(r["bx0"]), int(r["by0"]))
            v = (int(r["bx1"]), int(r["by1"]))
            lanes = float(r["lanes"])
            if u == v:
                continue
            eid = len(edges)
            d_raw = math.hypot(v[0] - u[0], v[1] - u[1]) * BM
            edges.append((u, v, lanes, d_raw))
            adj[u].append((v, eid))
            adj[v].append((u, eid))

    raw_km = sum(e[3] for e in edges)
    raw_lkm = sum(e[3] * e[2] for e in edges)

    # Trace maximal degree-2 chains between junctions (deg != 2)
    vis = [False] * len(edges)
    smooth_km = 0.0
    smooth_lkm = 0.0
    n_chains = 0

    def trace_from(start_node, first_v, first_eid):
        pts = [start_node, first_v]
        vis[first_eid] = True
        chain_eids = [first_eid]
        cur = first_v
        while len(adj[cur]) == 2:
            nxt_pair = None
            for nb, eid in adj[cur]:
                if not vis[eid]:
                    nxt_pair = (nb, eid)
                    break
            if nxt_pair is None:
                break
            nb, eid = nxt_pair
            vis[eid] = True
            chain_eids.append(eid)
            pts.append(nb)
            cur = nb
        return pts, chain_eids

    for u, nbrs in adj.items():
        if len(nbrs) != 2:
            for nb, eid in nbrs:
                if not vis[eid]:
                    pts, ceids = trace_from(u, nb, eid)
                    r_len = sum(edges[i][3] for i in ceids)
                    s_len = smooth_chain_length(pts, iters=6) * BM
                    ratio = s_len / max(1e-9, r_len)
                    smooth_km += s_len
                    smooth_lkm += sum(edges[i][3] * ratio * edges[i][2] for i in ceids)
                    n_chains += 1

    # Any closed rings (all deg == 2)
    for eid, (u, v, lanes, d_raw) in enumerate(edges):
        if not vis[eid]:
            pts, ceids = trace_from(u, v, eid)
            r_len = sum(edges[i][3] for i in ceids)
            s_len = smooth_chain_length(pts, iters=6) * BM
            ratio = s_len / max(1e-9, r_len)
            smooth_km += s_len
            smooth_lkm += sum(edges[i][3] * ratio * edges[i][2] for i in ceids)
            n_chains += 1

    print(f"  [{name:6s}] Grid CSV: {len(edges):4d} segs, {n_chains:3d} chains | Raw={raw_km:7.1f} km ({raw_lkm:8.1f} dir-lkm) -> Smoothed={smooth_km:7.1f} km ({smooth_lkm:8.1f} dir-lkm) | Δlen={100*(smooth_km/raw_km - 1):+.2f}%")
    return raw_km, raw_lkm, smooth_km, smooth_lkm


def analyze_fhwa_geojson(name: str, gj_path: Path, grid_json: Path):
    g = json.load(open(grid_json))
    clat, clon = g["centerLat"], g["centerLon"]
    theta = math.radians(g["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    bm = g["blockMeters"]

    def to_b(lat, lon):
        e = (lon - clon) * lon_scale
        n = (lat - clat) * lat_scale
        return 128.0 + (e * cx_e + n * cx_n) / bm, 128.0 + (e * ry_e + n * ry_n) / bm

    d = json.load(open(gj_path))
    tot_km = 0.0
    tot_lkm = 0.0
    for feat in d["features"]:
        props = feat["properties"]
        lanes = float(props.get("THROUGH_LA") or 4)
        # THROUGH_LA is total bidirectional lanes; divided/oneway check:
        dir_lanes = max(1.0, lanes / 2.0)
        geom = feat["geometry"]
        lines = geom["coordinates"] if geom["type"] == "MultiLineString" else [geom["coordinates"]]
        for line in lines:
            pts = [to_b(lat, lon) for lon, lat in line]
            for i in range(len(pts) - 1):
                x0, y0 = pts[i]
                x1, y1 = pts[i + 1]
                if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                    seg_km = math.hypot(x1 - x0, y1 - y0) * BM
                    tot_km += seg_km
                    tot_lkm += seg_km * dir_lanes
    print(f"  [{name:6s}] Raw FHWA NHS GeoJSON: {tot_km:7.1f} km ({tot_lkm:8.1f} dir-lkm, assuming THROUGH_LA/2)")
    return tot_km, tot_lkm


def main():
    print("=== 8-Dir Grid Length vs Smooth Interpolated Curve vs Original GIS ===")
    for nm, csv_p, gj_p, gr_p in [
        ("DFW", ROOT / "tools/network-bench/out/dfw/dfw_highways.csv", ROOT / ".godot/dfw-inputs/dfw_ntad_highways.geojson", ROOT / "tools/network-bench/out/dfw/dfw_grid.json"),
        ("NYC", ROOT / "tools/network-bench/out/nyc/nyc_highways.csv", ROOT / ".godot/nyc-inputs/nyc_ntad_highways.geojson", ROOT / "tools/network-bench/out/nyc/nyc_grid.json"),
        ("LONDON", ROOT / "tools/network-bench/out/london/london_highways.csv", None, None),
    ]:
        raw_km, raw_lkm, sm_km, sm_lkm = analyze_grid_csv(nm, csv_p)
        if gj_p and gj_p.exists():
            o_km, o_lkm = analyze_fhwa_geojson(nm, gj_p, gr_p)
            print(f"           => Grid/Orig km = {raw_km/o_km:.3f}x ({100*(raw_km/o_km-1):+.1f}%) | Grid/Orig lane-km = {raw_lkm/o_lkm:.3f}x ({100*(raw_lkm/o_lkm-1):+.1f}%)")
            print(f"           => Smooth/Orig km = {sm_km/o_km:.3f}x ({100*(sm_km/o_km-1):+.1f}%)")


if __name__ == "__main__":
    main()
