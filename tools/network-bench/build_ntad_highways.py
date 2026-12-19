"""Build crisp, single-centerline, gap-free 8-direction freeways for NYC & DFW from official
US DOT FHWA National Highway System (NTAD) GeoJSON and map them to simulated UE flows/v/c."""
import json
import math
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


def simplify_rdp(pts: list[tuple[float, float]], eps: float) -> list[tuple[float, float]]:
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


def load_to_block(grid_json: Path):
    g = json.load(open(grid_json))
    clat, clon = g["centerLat"], g["centerLon"]
    theta = math.radians(g["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    bm = g["blockMeters"]

    def to_block(lat: float, lon: float) -> tuple[float, float]:
        e = (lon - clon) * lon_scale
        n = (lat - clat) * lat_scale
        return 128.0 + (e * cx_e + n * cx_n) / bm, 128.0 + (e * ry_e + n * ry_n) / bm

    return to_block


def clip_runs(pts: list[tuple[float, float]]):
    runs, cur = [], []
    for x, y in pts:
        if -1.0 <= x <= 256.0 and -1.0 <= y <= 256.0:
            cur.append((max(0.0, min(255.0, x)), max(0.0, min(255.0, y))))
        else:
            if len(cur) >= 2:
                runs.append(cur)
            cur = []
    if len(cur) >= 2:
        runs.append(cur)
    return runs


def process_city(city: str, write_csv: bool = False):
    in_dir = ROOT / ".godot" / f"{city}-inputs"
    out_dir = Path(__file__).resolve().parent / "out" / city
    cmp_json = ROOT / "tools" / "sim-explorer" / "public" / f"{city}-compare.json"
    to_block = load_to_block(out_dir / f"{city}_grid.json")

    d = json.load(open(cmp_json, encoding="utf-8")) if cmp_json.exists() else {"highways": []}
    # Index existing simulated UE highway (lanes, flow, vc) spatially
    hw_grid = defaultdict(list)
    for rec in d.get("highways", []):
        x0, y0, x1, y1 = rec[0], rec[1], rec[2], rec[3]
        lanes = rec[4] if len(rec) > 4 else 3.0
        flow = rec[5] if len(rec) > 5 else 0.0
        vc = rec[6] if len(rec) > 6 else 0.0
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        hw_grid[(int(mx), int(my))].append((mx, my, lanes, flow, vc))

    def lookup_ue(x0: float, y0: float, x1: float, y1: float, nhs_lanes: float):
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        cx, cy = int(mx), int(my)
        best = None
        best_d2 = 16.0
        for oy in range(-3, 4):
            for ox in range(-3, 4):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    d2 = (hx - mx) ** 2 + (hy - my) ** 2
                    if d2 < best_d2:
                        best_d2 = d2
                        best = (hl, hf, hvc)
        if best is None:
            return nhs_lanes, 0.0, 0.0
        max_f, max_vc = best[1], best[2]
        for oy in (-1, 0, 1):
            for ox in (-1, 0, 1):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    if (hx - mx) ** 2 + (hy - my) ** 2 <= 2.25 and hvc > max_vc:
                        max_vc = hvc
                        max_f = hf
        return nhs_lanes if nhs_lanes > 0 else best[0], max_f, max_vc

    raw = json.load(open(in_dir / f"{city}_ntad_freeways.geojson", encoding="utf-8"))
    # Build local length-weighted directional lane map from raw FHWA NHS segments (prevents max_l inflation!)
    local_lane_num = defaultdict(float)
    local_lane_den = defaultdict(float)
    orig_km = 0.0
    orig_lkm = 0.0
    # Chain FHWA NHS polyline pieces by quantized endpoint (~20m) within each SIGN1/LNAME route
    by_route = defaultdict(list)
    for f in raw["features"]:
        props = f.get("properties") or {}
        rname = (props.get("SIGN1") or props.get("LNAME") or "NHS").strip()
        th_lanes = props.get("THROUGH_LA")
        try:
            lanes_dir = max(1.0, min(6.0, float(th_lanes) / 2.0)) if th_lanes and float(th_lanes) > 0 else 2.5
        except (ValueError, TypeError):
            lanes_dir = 2.5
        geom = f.get("geometry") or {}
        gtype = geom.get("type")
        coords_list = [geom["coordinates"]] if gtype == "LineString" else (geom.get("coordinates") or [] if gtype == "MultiLineString" else [])
        for coords in coords_list:
            if len(coords) < 2:
                continue
            pts = [to_block(c[1], c[0]) for c in coords]
            if not any(-2.0 <= x <= 258.0 and -2.0 <= y <= 258.0 for x, y in pts):
                continue
            for i in range(len(pts) - 1):
                ax, ay = pts[i]
                bx, by = pts[i + 1]
                if 0 <= ax < 256 and 0 <= ay < 256 and 0 <= bx < 256 and 0 <= by < 256:
                    seg_b = math.hypot(bx - ax, by - ay)
                    if seg_b > 1e-6:
                        orig_km += seg_b * 0.768
                        orig_lkm += seg_b * 0.768 * lanes_dir
                        cell = (int(0.5 * (ax + bx)), int(0.5 * (ay + by)))
                        local_lane_num[cell] += seg_b * lanes_dir
                        local_lane_den[cell] += seg_b
            p0 = (round(pts[0][0] * 30), round(pts[0][1] * 30))
            p1 = (round(pts[-1][0] * 30), round(pts[-1][1] * 30))
            by_route[rname].append((p0, p1, pts, lanes_dir))

    def lookup_local_lanes(x0: int, y0: int, x1: int, y1: int, fallback: float) -> float:
        mx, my = int(0.5 * (x0 + x1)), int(0.5 * (y0 + y1))
        for rad in (0, 1, 2):
            num = den = 0.0
            for dy in range(-rad, rad + 1):
                for dx in range(-rad, rad + 1):
                    c = (mx + dx, my + dy)
                    if c in local_lane_den:
                        num += local_lane_num[c]
                        den += local_lane_den[c]
            if den > 0:
                return round(max(1.0, min(6.0, num / den)), 2)
        return round(fallback, 2)

    seg_lanes: dict[tuple[int, int, int, int], float] = {}
    for rname, items in by_route.items():
        adj = defaultdict(list)
        for idx, (n0, n1, _, _) in enumerate(items):
            adj[n0].append(idx)
            adj[n1].append(idx)
        used = [False] * len(items)
        order = [i for i, (n0, n1, _, _) in enumerate(items) if len(adj[n0]) == 1 or len(adj[n1]) == 1]
        order.extend(i for i in range(len(items)) if not (len(adj[items[i][0]]) == 1 or len(adj[items[i][1]]) == 1))
        for start in order:
            if used[start]:
                continue
            used[start] = True
            n0, n1, pts, lanes = items[start]
            chain = list(pts)
            head, tail = n0, n1
            l_sum, l_cnt = lanes, 1
            while True:
                nxt = next((j for j in adj[tail] if not used[j]), None)
                if nxt is None:
                    break
                used[nxt] = True
                a, b, p2, l2 = items[nxt]
                l_sum += l2; l_cnt += 1
                if a == tail:
                    chain.extend(p2[1:])
                    tail = b
                else:
                    chain.extend(reversed(p2[:-1]))
                    tail = a
            while True:
                prv = next((j for j in adj[head] if not used[j]), None)
                if prv is None:
                    break
                used[prv] = True
                a, b, p2, l2 = items[prv]
                l_sum += l2; l_cnt += 1
                if b == head:
                    chain = list(p2[:-1]) + chain
                    head = a
                else:
                    chain = list(reversed(p2[1:])) + chain
                    head = b
            fb_l = l_sum / l_cnt
            for run in clip_runs(chain):
                simp = simplify_rdp(run, eps=0.65)
                snapped = []
                for x, y in simp:
                    ix, iy = max(0, min(255, int(round(x)))), max(0, min(255, int(round(y))))
                    if not snapped or snapped[-1] != (ix, iy):
                        snapped.append((ix, iy))
                for i in range(len(snapped) - 1):
                    ax, ay = snapped[i]
                    bx, by = snapped[i + 1]
                    for x0, y0, x1, y1 in trace_8dir(ax, ay, bx, by):
                        if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                            key = (x0, y0, x1, y1) if (x0, y0) < (x1, y1) else (x1, y1, x0, y0)
                            if key not in seg_lanes:
                                seg_lanes[key] = lookup_local_lanes(x0, y0, x1, y1, fb_l)

    # Prune tiny 1-cell dangling spurs (e.g., short highway stub ramps)
    adj_g = defaultdict(set)
    for (x0, y0, x1, y1) in seg_lanes:
        adj_g[(x0, y0)].add((x1, y1))
        adj_g[(x1, y1)].add((x0, y0))
    to_drop = set()
    for (x0, y0, x1, y1) in seg_lanes:
        d0, d1 = len(adj_g[(x0, y0)]), len(adj_g[(x1, y1)])
        if (d0 == 1 and d1 >= 3) or (d1 == 1 and d0 >= 3):
            to_drop.add((x0, y0, x1, y1))
    for k in to_drop:
        del seg_lanes[k]

    grid_km = sum(math.hypot(x1 - x0, y1 - y0) * 0.768 for (x0, y0, x1, y1) in seg_lanes)
    grid_lkm = sum(math.hypot(x1 - x0, y1 - y0) * 0.768 * l for (x0, y0, x1, y1), l in seg_lanes.items())

    if write_csv:
        import csv
        csv_path = out_dir / f"{city}_highways.csv"
        with open(csv_path, "w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "speed_kmh"])
            for (x0, y0, x1, y1), lanes in sorted(seg_lanes.items()):
                w.writerow([x0, y0, x1, y1, lanes, 105.0])
        print(f"[{city.upper()}] Wrote clean 8-dir NHS {csv_path.name}: {len(seg_lanes):,} segs | Grid={grid_km:.0f} km ({grid_lkm:.0f} dir-lkm) vs Raw NHS={orig_km:.0f} km ({orig_lkm:.0f} dir-lkm, {100*(grid_lkm/max(1,orig_lkm)-1):+.1f}%)")

    if cmp_json.exists():
        hw_out = []
        for (x0, y0, x1, y1), lanes in sorted(seg_lanes.items()):
            fx0, fy0, fx1, fy1 = x0 + 0.5, y0 + 0.5, x1 + 0.5, y1 + 0.5
            ul, uf, uvc = lookup_ue(fx0, fy0, fx1, fy1, lanes)
            hw_out.append([fx0, fy0, fx1, fy1, round(ul, 1), round(uf), round(uvc, 2)])
        d["highways"] = hw_out
        with open(cmp_json, "w", encoding="utf-8") as f:
            json.dump(d, f, separators=(",", ":"))
        print(f"[{city.upper()}] FHWA NHS single-centerline highways: {len(hw_out):,} 8-dir segs (pruned {len(to_drop)} whiskers) -> {cmp_json.stat().st_size / 1024:.0f} KB")


if __name__ == "__main__":
    args = sys.argv[1:]
    write_csv = "--write-csv" in args
    cities = [a for a in args if not a.startswith("--")] or ["nyc", "dfw"]
    for c in cities:
        process_city(c, write_csv=write_csv)
