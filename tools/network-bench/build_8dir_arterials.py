"""Chain LA OSM primary/trunk ways and snap to crisp 8-direction (0/45/90 deg) corridors."""
import json
import math
import re
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RAW = ROOT / "tools" / "age-pyramid" / "data" / "metro" / "highways-raw.json"
GRID = ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"
EXPLORER_JSON = ROOT / "tools" / "sim-explorer" / "public" / "la-data.json"


def parse_lanes(tags: dict) -> float:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1")
    is_trunk = tags.get("highway") == "trunk"
    if m:
        n = int(m.group(0))
        return float(max(1, min(5, n))) if oneway else float(max(1, min(4, round(n / 2.0))))
    return 3.0 if is_trunk else 2.0


def simplify_rdp(pts: list[tuple[float, float]], eps: float) -> list[tuple[float, float]]:
    if len(pts) <= 2:
        return pts
    x0, y0 = pts[0]
    x1, y1 = pts[-1]
    dx, dy = x1 - x0, y1 - y0
    len2 = dx * dx + dy * dy
    max_d = -1.0
    max_i = 0
    for i in range(1, len(pts) - 1):
        px, py = pts[i]
        if len2 < 1e-9:
            d = math.hypot(px - x0, py - y0)
        else:
            t = max(0.0, min(1.0, ((px - x0) * dx + (py - y0) * dy) / len2))
            d = math.hypot(px - (x0 + t * dx), py - (y0 + t * dy))
        if d > max_d:
            max_d = d
            max_i = i
    if max_d > eps:
        left = simplify_rdp(pts[: max_i + 1], eps)
        right = simplify_rdp(pts[max_i:], eps)
        return left[:-1] + right
    return [pts[0], pts[-1]]


def trace_8dir(x0: int, y0: int, x1: int, y1: int) -> list[tuple[int, int, int, int]]:
    """Trace an 8-direction corridor from (x0,y0) to (x1,y1) using balanced diagonal + straight runs."""
    segs = []
    cx, cy = x0, y0
    dx, dy = x1 - x0, y1 - y0
    sx = 1 if dx > 0 else (-1 if dx < 0 else 0)
    sy = 1 if dy > 0 else (-1 if dy < 0 else 0)
    adx, ady = abs(dx), abs(dy)
    diag = min(adx, ady)
    straight = max(adx, ady) - diag
    # Place half the straight run, then the diagonal run, then the remaining straight run (looks clean & centered!)
    s1 = straight // 2
    s2 = straight - s1
    stx, sty = (sx, 0) if adx >= ady else (0, sy)

    def step_run(count: int, ux: int, uy: int):
        nonlocal cx, cy
        for _ in range(count):
            nx, ny = cx + ux, cy + uy
            segs.append((cx, cy, nx, ny))
            cx, cy = nx, ny

    step_run(s1, stx, sty)
    step_run(diag, sx, sy)
    step_run(s2, stx, sty)
    return segs


def main():
    g = json.load(open(GRID))
    clon, clat = g["centerLon"], g["centerLat"]
    lsc, latsc = g["lonScale"], g["latScale"]
    ce, cn = g["colEast"], g["colNorth"]
    re_, rn = g["rowEast"], g["rowNorth"]

    def to_block(lon: float, lat: float) -> tuple[float, float]:
        e = (lon - clon) * lsc
        n = (lat - clat) * latsc
        col = 128.0 + (e * ce + n * cn) / (768.0 ** 2)
        row = 128.0 + (e * re_ + n * rn) / (768.0 ** 2)
        return col, row

    print("Loading highways-raw.json...", flush=True)
    raw_data = json.load(open(RAW, encoding="utf-8"))

    # Group ways by road name and chain connected node sequences into long polylines
    ways_by_name = defaultdict(list)
    for el in raw_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        hw = tags.get("highway")
        if hw not in ("primary", "trunk"):
            continue
        geom = el.get("geometry")
        nodes = el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        name = (tags.get("name") or tags.get("ref") or f"unnamed_{hw}").strip()
        pts = [to_block(pt["lon"], pt["lat"]) for pt in geom]
        ways_by_name[name].append((nodes[0], nodes[-1], pts, parse_lanes(tags), hw == "trunk"))

    seg_roads: dict[tuple[int, int, int, int], dict[str, list]] = defaultdict(dict)
    chains_built = 0

    for name, items in ways_by_name.items():
        # Build adjacency by endpoint node ID to chain consecutive ways of the same boulevard
        adj = defaultdict(list)
        for idx, (n0, n1, _, _, _) in enumerate(items):
            adj[n0].append(idx)
            adj[n1].append(idx)
        used = [False] * len(items)

        for start_i in range(len(items)):
            if used[start_i]:
                continue
            used[start_i] = True
            n0, n1, pts, lanes, is_trunk = items[start_i]
            chain_pts = list(pts)
            head_n, tail_n = n0, n1
            max_lanes = lanes
            any_trunk = is_trunk

            # Extend forward
            while True:
                nxt = next((j for j in adj[tail_n] if not used[j]), None)
                if nxt is None:
                    break
                used[nxt] = True
                a, b, p2, l2, t2 = items[nxt]
                if l2 > max_lanes: max_lanes = l2
                if t2: any_trunk = True
                if a == tail_n:
                    chain_pts.extend(p2[1:])
                    tail_n = b
                else:
                    chain_pts.extend(reversed(p2[:-1]))
                    tail_n = a

            # Extend backward
            while True:
                prv = next((j for j in adj[head_n] if not used[j]), None)
                if prv is None:
                    break
                used[prv] = True
                a, b, p2, l2, t2 = items[prv]
                if l2 > max_lanes: max_lanes = l2
                if t2: any_trunk = True
                if b == head_n:
                    chain_pts = p2[:-1] + chain_pts
                    head_n = a
                else:
                    chain_pts = list(reversed(p2[1:])) + chain_pts
                    head_n = b

            chains_built += 1
            # Simplify chained polyline so true 45-deg corridors become clean long vectors
            simp = simplify_rdp(chain_pts, eps=0.55)
            for k in range(len(simp) - 1):
                ax, ay = int(round(simp[k][0])), int(round(simp[k][1]))
                bx, by = int(round(simp[k + 1][0])), int(round(simp[k + 1][1]))
                if ax == bx and ay == by:
                    continue
                for x0, y0, x1, y1 in trace_8dir(ax, ay, bx, by):
                    if 0 <= x0 <= 256 and 0 <= y0 <= 256 and 0 <= x1 <= 256 and 0 <= y1 <= 256:
                        key = (x0, y0, x1, y1) if (x0, y0) < (x1, y1) else (x1, y1, x0, y0)
                        rec = seg_roads[key].get(name)
                        if rec is None:
                            seg_roads[key][name] = [max_lanes, any_trunk]
                        else:
                            if max_lanes > rec[0]: rec[0] = max_lanes
                            if any_trunk: rec[1] = True

    # Attach simulated arterial flow & v/c from la-data.json
    d = json.load(open(EXPLORER_JSON))
    b2z = {(bx, by): zid for bx, by, zid, _, _ in d["blocks"]}
    coord_to_z = {(round(z["cx"], 2), round(z["cy"], 2)): z["id"] for z in d["zones"]}
    edge_stats = {}
    z_art_flow, z_art_vc, z_art_cflow = defaultdict(list), defaultdict(list), defaultdict(list)
    for x0, y0, x1, y1, bf, bvc, cf in d.get("arterials", []):
        u = coord_to_z.get((round(x0, 2), round(y0, 2)))
        v = coord_to_z.get((round(x1, 2), round(y1, 2)))
        if u is not None and v is not None:
            key = (u, v) if u < v else (v, u)
            edge_stats[key] = (bf, bvc, cf)
            for node in (u, v):
                z_art_flow[node].append(bf)
                z_art_vc[node].append(bvc)
                z_art_cflow[node].append(cf)

    def zone_near(gx: int, gy: int):
        for ox, oy in ((0, 0), (-1, 0), (0, -1), (-1, -1)):
            z = b2z.get((gx + ox, gy + oy))
            if z is not None:
                return z
        return None

    out_segs = []
    diag_count = 0
    for (x0, y0, x1, y1), rmap in seg_roads.items():
        z0 = zone_near(x0, y0)
        z1 = zone_near(x1, y1)
        if z0 is None and z1 is None:
            continue
        lanes = min(6.0, sum(v[0] for v in rmap.values()))
        is_trunk = 1 if any(v[1] for v in rmap.values()) else 0
        if x0 != x1 and y0 != y1:
            diag_count += 1
        bf = bvc = cf = 0.0
        if z0 is not None and z1 is not None and z0 != z1:
            key = (z0, z1) if z0 < z1 else (z1, z0)
            if key in edge_stats:
                bf, bvc, cf = edge_stats[key]
        if bf == 0.0:
            zz = z0 if z0 is not None else z1
            if zz in z_art_flow:
                bf = sum(z_art_flow[zz]) / len(z_art_flow[zz])
                bvc = sum(z_art_vc[zz]) / len(z_art_vc[zz])
                cf = sum(z_art_cflow[zz]) / len(z_art_cflow[zz])
        out_segs.append([x0, y0, x1, y1, round(lanes, 1), is_trunk, round(bf), round(bvc, 2), round(cf)])

    d["arterialRoads"] = out_segs
    with open(EXPLORER_JSON, "w") as out:
        json.dump(d, out, separators=(",", ":"))
    print(f"Chained {chains_built:,} boulevard polylines -> {len(out_segs):,} crisp 8-dir segments ({diag_count:,} diagonal = {100*diag_count/max(1,len(out_segs)):.1f}%).")


if __name__ == "__main__":
    main()
