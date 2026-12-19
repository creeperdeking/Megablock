"""Attach crisp 8-dir Motorways (with UE v/c), Major A-Roads (with UE v/c), and trunk-locked Passenger Rail
(with exact lineCount from london_rail.csv) to tools/sim-explorer/public/london-compare.json."""
import csv
import json
import math
import re
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "london-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "london"
CMP_JSON = ROOT / "tools" / "sim-explorer" / "public" / "london-compare.json"
KIND_CODE = {"subway": 0, "light_rail": 1, "commuter": 2}


def parse_lanes(tags: dict, default_lanes: float) -> float:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1") or tags.get("highway") == "motorway"
    if m:
        n = int(m.group(0))
        return float(max(1, min(6, n))) if oneway else float(max(1, min(5, round(n / 2.0))))
    return default_lanes


def simplify_rdp(pts, eps: float):
    if len(pts) <= 2:
        return pts
    x0, y0 = pts[0]
    x1, y1 = pts[-1]
    dx, dy = x1 - x0, y1 - y0
    len2 = dx * dx + dy * dy
    max_d, max_i = -1.0, 0
    for i in range(1, len(pts) - 1):
        px, py = pts[i]
        if len2 < 1e-9:
            d = math.hypot(px - x0, py - y0)
        else:
            t = max(0.0, min(1.0, ((px - x0) * dx + (py - y0) * dy) / len2))
            d = math.hypot(px - (x0 + t * dx), py - (y0 + t * dy))
        if d > max_d:
            max_d, max_i = d, i
    if max_d > eps:
        return simplify_rdp(pts[: max_i + 1], eps)[:-1] + simplify_rdp(pts[max_i:], eps)
    return [pts[0], pts[-1]]


def trace_8dir(x0: int, y0: int, x1: int, y1: int):
    segs = []
    cx, cy = x0, y0
    dx, dy = x1 - x0, y1 - y0
    sx = 1 if dx > 0 else (-1 if dx < 0 else 0)
    sy = 1 if dy > 0 else (-1 if dy < 0 else 0)
    adx, ady = abs(dx), abs(dy)
    diag = min(adx, ady)
    straight = max(adx, ady) - diag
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


def resample_poly(pts, step=0.35):
    if len(pts) < 2:
        return pts
    out = [pts[0]]
    for i in range(len(pts) - 1):
        x0, y0 = pts[i]
        x1, y1 = pts[i + 1]
        d = math.hypot(x1 - x0, y1 - y0)
        if d < 1e-6:
            continue
        n = max(1, int(math.ceil(d / step)))
        for k in range(1, n + 1):
            t = k / n
            out.append((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t))
    return out


def chain_locked_roads(ways_by_name: dict[str, list], eps=0.65):
    """Chain OSM ways by road ref/name and trace with canonical trunk locking so divided dual-carriageway
    UK motorways (M25, M1, M4) & A-roads merge cleanly into ONE continuous centerline with zero spurs!"""
    chains = []
    for name, items in ways_by_name.items():
        adj = defaultdict(list)
        for idx, (n0, n1, _, _, _) in enumerate(items):
            adj[n0].append(idx)
            adj[n1].append(idx)
        used = [False] * len(items)
        order = [i for i, (n0, n1, _, _, _) in enumerate(items) if len(adj[n0]) == 1 or len(adj[n1]) == 1]
        order.extend(i for i in range(len(items)) if not (len(adj[items[i][0]]) == 1 or len(adj[items[i][1]]) == 1))
        for start in order:
            if used[start]:
                continue
            used[start] = True
            n0, n1, pts, lanes, flag = items[start]
            chain = list(pts)
            head, tail = n0, n1
            ml, af = lanes, flag
            while True:
                nxt = next((j for j in adj[tail] if not used[j]), None)
                if nxt is None: break
                used[nxt] = True
                a, b, p2, l2, f2 = items[nxt]
                if l2 > ml: ml = l2
                if f2: af = True
                if a == tail: chain.extend(p2[1:]); tail = b
                else: chain.extend(reversed(p2[:-1])); tail = a
            while True:
                prv = next((j for j in adj[head] if not used[j]), None)
                if prv is None: break
                used[prv] = True
                a, b, p2, l2, f2 = items[prv]
                if l2 > ml: ml = l2
                if f2: af = True
                if b == head: chain = list(p2[:-1]) + chain; head = a
                else: chain = list(reversed(p2[1:])) + chain; head = b
            L = sum(math.hypot(chain[i + 1][0] - chain[i][0], chain[i + 1][1] - chain[i][1]) for i in range(len(chain) - 1))
            if L >= 0.8:
                chains.append((L, name, chain, ml, af))

    chains.sort(key=lambda x: -x[0])
    seg_meta = {}
    trunk_nodes = set()

    def nearest_node(x, y):
        ix, iy = int(round(x)), int(round(y))
        best, bd2 = None, 1.35 * 1.35
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                c = (ix + dx, iy + dy)
                if c in trunk_nodes:
                    d2 = (c[0] - x) ** 2 + (c[1] - y) ** 2
                    if d2 <= bd2:
                        bd2 = d2; best = c
        return best

    def emit(sub, ml, af, sa=None, ea=None):
        simp = simplify_rdp(sub, eps=eps)
        snapped = []
        for idx, (x, y) in enumerate(simp):
            if idx == 0 and sa is not None: ix, iy = sa
            elif idx == len(simp) - 1 and ea is not None: ix, iy = ea
            else: ix, iy = max(0, min(255, int(round(x)))), max(0, min(255, int(round(y))))
            if not snapped or snapped[-1] != (ix, iy):
                snapped.append((ix, iy))
        for i in range(len(snapped) - 1):
            for x0, y0, x1, y1 in trace_8dir(snapped[i][0], snapped[i][1], snapped[i + 1][0], snapped[i + 1][1]):
                if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                    key = (x0, y0, x1, y1) if (x0, y0) < (x1, y1) else (x1, y1, x0, y0)
                    if key not in seg_meta:
                        seg_meta[key] = [ml, af]
                    else:
                        if ml > seg_meta[key][0]: seg_meta[key][0] = ml
                        if af: seg_meta[key][1] = True
                    trunk_nodes.add((x0, y0)); trunk_nodes.add((x1, y1))

    for _, _, chain, ml, af in chains:
        runs, cur = [], []
        for x, y in chain:
            if -1.0 <= x <= 256.0 and -1.0 <= y <= 256.0:
                cur.append((max(0.0, min(255.0, x)), max(0.0, min(255.0, y))))
            else:
                if len(cur) >= 2: runs.append(cur)
                cur = []
        if len(cur) >= 2: runs.append(cur)
        for run in runs:
            if not trunk_nodes:
                emit(run, ml, af)
                continue
            dense = resample_poly(run, step=0.4)
            locks = [nearest_node(x, y) for x, y in dense]
            i, n = 0, len(dense)
            while i < n:
                if locks[i] is not None: i += 1; continue
                j = i
                while j < n and locks[j] is None: j += 1
                sa = locks[i - 1] if i > 0 else None
                ea = locks[j] if j < n else None
                sub = dense[max(0, i - 1) : min(n, j + 1)]
                if sa is not None and ea is not None and math.hypot(ea[0] - sa[0], ea[1] - sa[1]) < 2.8:
                    i = j; continue
                emit(sub, ml, af, sa, ea)
                i = j
    return seg_meta


def main():
    g = json.load(open(OUT_DIR / "london_grid.json"))
    clat, clon, bm = g["centerLat"], g["centerLon"], g["blockMeters"]
    lat_s, lon_s = 111260.0, 111320.0 * math.cos(math.radians(clat))
    to_block = lambda lat, lon: (128.0 + (lon - clon) * lon_s / bm, 128.0 - (lat - clat) * lat_s / bm)

    d = json.load(open(CMP_JSON, encoding="utf-8"))

    # Spatial index of simulated UE highway links
    hw_grid = defaultdict(list)
    for rec in d["highways"]:
        x0, y0, x1, y1 = rec[0], rec[1], rec[2], rec[3]
        lanes, flow, vc = (rec[4] if len(rec) > 4 else 3.0), (rec[5] if len(rec) > 5 else 0.0), (rec[6] if len(rec) > 6 else 0.0)
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        hw_grid[(int(mx), int(my))].append((mx, my, lanes, flow, vc))

    def lookup_hw_ue(x0, y0, x1, y1, fb_lanes):
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        cx, cy = int(mx), int(my)
        best, bd2 = None, 9.0
        for oy in range(-2, 3):
            for ox in range(-2, 3):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    d2 = (hx - mx) ** 2 + (hy - my) ** 2
                    if d2 < bd2: bd2 = d2; best = (hl, hf, hvc)
        if best is None:
            return fb_lanes, 0.0, 0.0
        mf, mvc = best[1], best[2]
        for oy in (-1, 0, 1):
            for ox in (-1, 0, 1):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    if (hx - mx) ** 2 + (hy - my) ** 2 <= 1.8 and hvc > mvc:
                        mvc = hvc; mf = hf
        return max(fb_lanes, best[0]), mf, mvc

    # 1. Trunk-locked 8-dir Motorways (M25, M1, M2, M3, M4, M11, M20, M23, M40) with true LOCAL directional lanes
    hw_raw = json.load(open(IN_DIR / "london_highways.json", encoding="utf-8"))
    hw_by_name = defaultdict(list)
    hw_lane_num = defaultdict(float)
    hw_lane_den = defaultdict(float)
    for el in hw_raw["elements"]:
        if el.get("type") != "way": continue
        tags = el.get("tags") or {}
        if tags.get("highway") != "motorway": continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2: continue
        nm = (tags.get("ref") or tags.get("name") or "M").split(";")[0].strip()
        pts = [to_block(p["lat"], p["lon"]) for p in geom]
        dl = parse_lanes(tags, 3.0)
        for i in range(len(pts) - 1):
            ax, ay = pts[i]; bx, by = pts[i + 1]
            if 0 <= ax < 256 and 0 <= ay < 256 and 0 <= bx < 256 and 0 <= by < 256:
                sb = math.hypot(bx - ax, by - ay)
                if sb > 1e-6:
                    c = (int(0.5 * (ax + bx)), int(0.5 * (ay + by)))
                    hw_lane_num[c] += sb * dl
                    hw_lane_den[c] += sb
        hw_by_name[nm].append((nodes[0], nodes[-1], pts, dl, True))
    hw_segs = chain_locked_roads(hw_by_name, eps=0.65)
    # Replace chain-max lanes with local length-weighted directional motorway lanes
    hw_local_segs = {}
    for (x0, y0, x1, y1), (fb_l, flag) in hw_segs.items():
        mx, my = int(0.5 * (x0 + x1)), int(0.5 * (y0 + y1))
        loc_l = fb_l
        for rad in (0, 1, 2):
            num = den = 0.0
            for dy in range(-rad, rad + 1):
                for dx in range(-rad, rad + 1):
                    c = (mx + dx, my + dy)
                    if c in hw_lane_den:
                        num += hw_lane_num[c]; den += hw_lane_den[c]
            if den > 0:
                loc_l = round(max(1.5, min(5.0, num / den)), 2)
                break
        hw_local_segs[(x0, y0, x1, y1)] = (loc_l, flag)

    if "--write-csv" in sys.argv:
        csv_path = OUT_DIR / "london_highways.csv"
        with open(csv_path, "w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "speed_kmh"])
            for (x0, y0, x1, y1), (lanes, _) in sorted(hw_local_segs.items()):
                w.writerow([x0, y0, x1, y1, lanes, 110.0])
        gkm = sum(math.hypot(x1 - x0, y1 - y0) * 0.768 for (x0, y0, x1, y1) in hw_local_segs)
        glkm = sum(math.hypot(x1 - x0, y1 - y0) * 0.768 * l for (x0, y0, x1, y1), (l, _) in hw_local_segs.items())
        print(f"[LONDON] Wrote clean 8-dir {csv_path.name}: {len(hw_local_segs):,} segs | {gkm:.0f} km ({glkm:.0f} dir-lkm)")

    hw_out = []
    for (x0, y0, x1, y1), (lanes, _) in sorted(hw_local_segs.items()):
        fx0, fy0, fx1, fy1 = x0 + 0.5, y0 + 0.5, x1 + 0.5, y1 + 0.5
        ul, uf, uvc = lookup_hw_ue(fx0, fy0, fx1, fy1, lanes)
        hw_out.append([fx0, fy0, fx1, fy1, round(lanes, 1), round(uf), round(uvc, 2)])

    # 2. Trunk-locked 8-dir Major Arterials (A-roads: trunk + primary) with UE v/c
    b2z = {(b[0], b[1]): b[2] for b in d["blocks"]}
    coord_to_z = {(round(z["cx"], 2), round(z["cy"], 2)): z["id"] for z in d["zones"]}
    art_edge_stats = {}
    z_art_flow, z_art_vc = defaultdict(list), defaultdict(list)
    for rec in d.get("arterials", []):
        u = coord_to_z.get((round(rec[0], 2), round(rec[1], 2)))
        v = coord_to_z.get((round(rec[2], 2), round(rec[3], 2)))
        if u is not None and v is not None:
            key = (u, v) if u < v else (v, u)
            art_edge_stats[key] = (rec[4], rec[5])
            for node in (u, v):
                z_art_flow[node].append(rec[4]); z_art_vc[node].append(rec[5])

    def zone_near(gx, gy):
        for ox, oy in ((0, 0), (-1, 0), (0, -1), (-1, -1)):
            z = b2z.get((gx + ox, gy + oy))
            if z is not None: return z
        return None

    art_raw = json.load(open(IN_DIR / "london_arterials.json", encoding="utf-8"))
    art_by_name = defaultdict(list)
    for el in art_raw["elements"]:
        if el.get("type") != "way": continue
        tags = el.get("tags") or {}
        hw = tags.get("highway")
        if hw not in ("trunk", "primary"): continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2: continue
        nm = (tags.get("ref") or tags.get("name") or hw).split(";")[0].strip()
        is_t = hw == "trunk"
        art_by_name[nm].append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom], parse_lanes(tags, 2.5 if is_t else 1.8), is_t))
    art_segs = chain_locked_roads(art_by_name, eps=0.65)
    art_roads_out = []
    for (x0, y0, x1, y1), (lanes, is_t) in sorted(art_segs.items()):
        z0, z1 = zone_near(x0, y0), zone_near(x1, y1)
        if z0 is None and z1 is None: continue
        bf = bvc = 0.0
        if z0 is not None and z1 is not None and z0 != z1:
            key = (z0, z1) if z0 < z1 else (z1, z0)
            if key in art_edge_stats: bf, bvc = art_edge_stats[key]
        if bf == 0.0:
            zz = z0 if z0 is not None else z1
            if zz in z_art_flow:
                bf = sum(z_art_flow[zz]) / len(z_art_flow[zz])
                bvc = sum(z_art_vc[zz]) / len(z_art_vc[zz])
        art_roads_out.append([x0, y0, x1, y1, round(lanes, 1), 1 if is_t else 0, round(bf), round(bvc, 2)])

    # 3. Trunk-locked Passenger Rail with lineCount directly from london_rail.csv!
    rail_out = []
    with open(OUT_DIR / "london_rail.csv", encoding="utf-8") as f:
        for r in csv.DictReader(f):
            k = KIND_CODE.get(r["kind"].strip(), -1)
            if k >= 0:
                rail_out.append([int(r["bx0"]), int(r["by0"]), int(r["bx1"]), int(r["by1"]), k, int(r.get("lines") or 1)])

    d["highways"] = hw_out
    d["arterialRoads"] = art_roads_out
    d["railLines"] = rail_out
    with open(CMP_JSON, "w", encoding="utf-8") as f:
        json.dump(d, f, separators=(",", ":"))
    print(f"[LONDON] {CMP_JSON.name}: {len(hw_out):,} motorways, {len(art_roads_out):,} A-roads, {len(rail_out):,} rail segs ({CMP_JSON.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    main()
