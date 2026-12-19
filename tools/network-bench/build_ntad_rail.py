"""Build continuous, single-centerline, gap-free 8-direction rail networks for LA, NYC, and DFW
from official US DOT BTS National Transit Map (NTAD) GTFS GeoJSON + Metrolink GTFS.

Uses canonical trunk locking: the longest routes establish the 8-dir trunk grid nodes first,
and subsequent routes that share a corridor lock onto those exact trunk nodes instead of
creating parallel RDP-shifted double/triple lines."""
import csv
import io
import json
import math
import zipfile
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
KIND_CODE = {"subway": 0, "light_rail": 1, "commuter": 2}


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


def resample_polyline(pts: list[tuple[float, float]], step=0.30) -> list[tuple[float, float]]:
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


def load_to_block_la():
    g = json.load(open(ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"))
    clon, clat = g["centerLon"], g["centerLat"]
    lsc, latsc = g["lonScale"], g["latScale"]
    ce, cn = g["colEast"], g["colNorth"]
    re_, rn = g["rowEast"], g["rowNorth"]

    def to_block(lat: float, lon: float) -> tuple[float, float]:
        e = (lon - clon) * lsc
        n = (lat - clat) * latsc
        return 128.0 + (e * ce + n * cn) / (768.0 ** 2), 128.0 + (e * re_ + n * rn) / (768.0 ** 2)

    return to_block


def load_to_block_city(grid_json: Path):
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


def poly_length(pts: list[tuple[float, float]]) -> float:
    return sum(math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]) for i in range(len(pts) - 1))


def clip_to_grid(pts: list[tuple[float, float]]) -> list[list[tuple[float, float]]]:
    runs = []
    cur = []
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


def dedup_and_trace_polylines(named_lines: list[tuple[str, str, list[tuple[float, float]]]], eps=0.65):
    """Deduplicate GTFS shapes per branch, then trace longest-first with canonical trunk locking
    so routes sharing a physical track snap cleanly onto one single 8-dir centerline."""
    # 1. Deduplicate identical terminal pairs per (kind, route_name) -> keep longest
    best_by_branch: dict[tuple, tuple[float, list[tuple[float, float]]]] = {}
    for kind, rname, pts in named_lines:
        if len(pts) < 2:
            continue
        p0 = (int(pts[0][0] // 3), int(pts[0][1] // 3))
        p1 = (int(pts[-1][0] // 3), int(pts[-1][1] // 3))
        end_key = (p0, p1) if p0 <= p1 else (p1, p0)
        bkey = (kind, rname, end_key)
        L = poly_length(pts)
        prev = best_by_branch.get(bkey)
        if prev is None or L > prev[0]:
            best_by_branch[bkey] = (L, pts)

    # 2. Drop short-turn sub-shapes within the same route
    by_route = defaultdict(list)
    for (kind, rname, _), (L, pts) in best_by_branch.items():
        by_route[(kind, rname)].append((L, pts))

    kept_by_kind = defaultdict(list)
    for (kind, rname), lst in by_route.items():
        lst.sort(key=lambda x: -x[0])
        route_grid_cells = set()
        for L, pts in lst:
            sample_cells = {(int(round(x)) // 2, int(round(y)) // 2) for x, y in pts}
            if not route_grid_cells or len(sample_cells - route_grid_cells) >= 3:
                kept_by_kind[kind].append((L, rname, pts))
                route_grid_cells |= sample_cells

    # 3. Canonical trunk locking per rail kind (longest lines establish canonical 8-dir trunk vertices first!)
    segs_set = {}
    seg_routes: dict[tuple[str, int, int, int, int], set[str]] = defaultdict(set)
    total_branches = 0

    for kind, routes in kept_by_kind.items():
        routes.sort(key=lambda x: -x[0])
        total_branches += len(routes)
        # Existing canonical grid nodes & edges for this rail kind
        trunk_nodes: set[tuple[int, int]] = set()
        trunk_adj: dict[tuple[int, int], set[tuple[int, int]]] = defaultdict(set)
        snap_r = 1.55 if kind == "commuter" else 1.15
        snap_r2 = snap_r * snap_r

        def nearest_trunk(x: float, y: float):
            ix, iy = int(round(x)), int(round(y))
            best = None
            best_d2 = snap_r2
            for dy in (-2, -1, 0, 1, 2):
                for dx in (-2, -1, 0, 1, 2):
                    cand = (ix + dx, iy + dy)
                    if cand in trunk_nodes:
                        d2 = (cand[0] - x) ** 2 + (cand[1] - y) ** 2
                        if d2 <= best_d2:
                            best_d2 = d2
                            best = cand
            return best

        def mark_trunk_path(u: tuple[int, int], v: tuple[int, int], rname: str):
            """Shortest BFS (up to 6 hops) on existing trunk graph between consecutive locked nodes to accumulate overlapping lineCount."""
            if u == v:
                return
            if v in trunk_adj[u]:
                a, b = (u, v) if u < v else (v, u)
                seg_routes[(kind, a[0], a[1], b[0], b[1])].add(rname)
                return
            from collections import deque
            q = deque([(u, [u])])
            vis = {u}
            while q:
                cur, path = q.popleft()
                if len(path) > 6:
                    continue
                for nxt in trunk_adj[cur]:
                    if nxt in vis:
                        continue
                    npath = path + [nxt]
                    if nxt == v:
                        for k in range(len(npath) - 1):
                            a, b = (npath[k], npath[k + 1]) if npath[k] < npath[k + 1] else (npath[k + 1], npath[k])
                            seg_routes[(kind, a[0], a[1], b[0], b[1])].add(rname)
                        return
                    vis.add(nxt)
                    q.append((nxt, npath))

        def emit_polyline_8dir(sub_pts: list[tuple[float, float]], rname: str, start_anchor=None, end_anchor=None):
            simp = simplify_rdp(sub_pts, eps=eps)
            snapped = []
            for idx, (x, y) in enumerate(simp):
                if idx == 0 and start_anchor is not None:
                    ix, iy = start_anchor
                elif idx == len(simp) - 1 and end_anchor is not None:
                    ix, iy = end_anchor
                else:
                    ix, iy = max(0, min(255, int(round(x)))), max(0, min(255, int(round(y))))
                if not snapped or snapped[-1] != (ix, iy):
                    snapped.append((ix, iy))
            for i in range(len(snapped) - 1):
                ax, ay = snapped[i]
                bx, by = snapped[i + 1]
                for x0, y0, x1, y1 in trace_8dir(ax, ay, bx, by):
                    if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                        a, b = ((x0, y0), (x1, y1)) if (x0, y0) < (x1, y1) else ((x1, y1), (x0, y0))
                        key = (kind, a[0], a[1], b[0], b[1])
                        segs_set[key] = rname
                        seg_routes[key].add(rname)
                        trunk_nodes.add(a)
                        trunk_nodes.add(b)
                        trunk_adj[a].add(b)
                        trunk_adj[b].add(a)

        for _, rname, pts in routes:
            for run in clip_to_grid(pts):
                if not trunk_nodes:
                    emit_polyline_8dir(run, rname)
                    continue

                dense = resample_polyline(run, step=0.30)
                locks = [nearest_trunk(x, y) for x, y in dense]

                # Accumulate overlapping lineCount along shared trunk runs!
                prev_lk = None
                for lk in locks:
                    if lk is not None:
                        if prev_lk is not None and lk != prev_lk:
                            mark_trunk_path(prev_lk, lk, rname)
                        prev_lk = lk
                    else:
                        prev_lk = None

                # Extract contiguous free (off-trunk) runs and trace ONLY genuinely diverging branches!
                i = 0
                n = len(dense)
                while i < n:
                    if locks[i] is not None:
                        i += 1
                        continue
                    j = i
                    while j < n and locks[j] is None:
                        j += 1
                    start_anc = locks[i - 1] if i > 0 else None
                    end_anc = locks[j] if j < n else None
                    sub = dense[max(0, i - 1) : min(n, j + 1)]
                    if start_anc is not None and end_anc is not None:
                        max_span = poly_length(sub)
                        chord = math.hypot(end_anc[0] - start_anc[0], end_anc[1] - start_anc[1])
                        if max_span < 3.5 and chord < 3.2:
                            mark_trunk_path(start_anc, end_anc, rname)
                            i = j
                            continue
                    if poly_length(sub) >= 1.2:
                        emit_polyline_8dir(sub, rname, start_anchor=start_anc, end_anchor=end_anc)
                    i = j

    by_kind = defaultdict(int)
    max_lines = defaultdict(int)
    segs_with_lines = {}
    for key, rname in segs_set.items():
        lc = max(1, len(seg_routes[key]))
        segs_with_lines[key] = (rname, lc)
        by_kind[key[0]] += 1
        if lc > max_lines[key[0]]:
            max_lines[key[0]] = lc
    return segs_with_lines, total_branches, dict(by_kind), dict(max_lines)


def extract_ntad_lines(geojson_path: Path, to_block, classifier):
    d = json.load(open(geojson_path, encoding="utf-8"))
    out = []
    for f in d["features"]:
        props = f.get("properties") or {}
        res = classifier(props)
        if res is None:
            continue
        kind, rname = res
        geom = f.get("geometry") or {}
        gtype = geom.get("type")
        coords_list = [geom["coordinates"]] if gtype == "LineString" else (geom.get("coordinates") or [] if gtype == "MultiLineString" else [])
        for coords in coords_list:
            if len(coords) < 2:
                continue
            pts = [to_block(c[1], c[0]) for c in coords]
            if any(0.0 <= x < 256.0 and 0.0 <= y < 256.0 for x, y in pts):
                out.append((kind, rname, pts))
    return out


def extract_metrolink_gtfs(zip_path: Path, to_block):
    out = []
    with zipfile.ZipFile(zip_path) as zf:
        routes = {}
        with zf.open("routes.txt") as f:
            for r in csv.DictReader(io.TextIOWrapper(f, encoding="utf-8-sig")):
                routes[r["route_id"]] = r.get("route_long_name") or r.get("route_short_name") or r["route_id"]
        shape_route = {}
        with zf.open("trips.txt") as f:
            for r in csv.DictReader(io.TextIOWrapper(f, encoding="utf-8-sig")):
                sid = r.get("shape_id")
                if sid and sid not in shape_route:
                    shape_route[sid] = routes.get(r["route_id"], r["route_id"])
        shapes = defaultdict(list)
        with zf.open("shapes.txt") as f:
            for r in csv.DictReader(io.TextIOWrapper(f, encoding="utf-8-sig")):
                shapes[r["shape_id"]].append((int(r["shape_pt_sequence"]), float(r["shape_pt_lat"]), float(r["shape_pt_lon"])))
    for sid, pts_raw in shapes.items():
        pts_raw.sort(key=lambda x: x[0])
        pts = [to_block(lat, lon) for _, lat, lon in pts_raw]
        rname = shape_route.get(sid, sid)
        if any(0.0 <= x < 256.0 and 0.0 <= y < 256.0 for x, y in pts):
            out.append(("commuter", f"Metrolink {rname}", pts))
    return out


def write_rail_csv(csv_path: Path, segs_with_lines: dict):
    csv_path.parent.mkdir(parents=True, exist_ok=True)
    with open(csv_path, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["kind", "bx0", "by0", "bx1", "by1", "name", "lines"])
        for (kind, x0, y0, x1, y1), (rname, lc) in sorted(segs_with_lines.items()):
            w.writerow([kind, x0, y0, x1, y1, rname[:40], lc])


def to_json_rail(segs_with_lines: dict) -> list[list[int]]:
    return [[x0, y0, x1, y1, KIND_CODE[kind], lc] for (kind, x0, y0, x1, y1), (_, lc) in sorted(segs_with_lines.items())]


def main():
    # --- 1. LOS ANGELES ---
    to_la = load_to_block_la()

    def cls_la(p):
        rt = str(p.get("route_type", "")).strip()
        name = (p.get("route_long_name") or p.get("route_short_name") or "").strip()
        nl = name.lower()
        if "coaster" in nl or "sprinter" in nl:
            return None
        if rt == "1": return ("subway", name)
        if rt == "0": return ("light_rail", name)
        if rt == "2": return ("commuter", name)
        return None

    la_lines = extract_ntad_lines(ROOT / ".godot" / "la-inputs" / "la_ntad_rail.geojson", to_la, cls_la)
    la_lines += extract_metrolink_gtfs(ROOT / ".godot" / "la-inputs" / "metrolink_gtfs.zip", to_la)
    la_segs, la_br, la_cnt, la_max = dedup_and_trace_polylines(la_lines, eps=0.65)
    write_rail_csv(ROOT / "tools" / "network-bench" / "out" / "la_rail.csv", la_segs)
    mm_path = ROOT / "tools" / "sim-explorer" / "public" / "la-multimode.json"
    mm = json.load(open(mm_path, encoding="utf-8"))
    mm["railLines"] = to_json_rail(la_segs)
    json.dump(mm, open(mm_path, "w", encoding="utf-8"), separators=(",", ":"))
    print(f"[LA]  {la_br} GTFS branches -> {len(la_segs)} locked 8-dir segs {la_cnt} | max trunk lines={la_max}")

    # --- 2. GREATER NEW YORK ---
    to_nyc = load_to_block_city(ROOT / "tools" / "network-bench" / "out" / "nyc" / "nyc_grid.json")

    def cls_nyc(p):
        rt = str(p.get("route_type", "")).strip()
        ag = (p.get("agency_id") or "").strip()
        sn = (p.get("route_short_name") or "").strip()
        ln = (p.get("route_long_name") or "").strip()
        comb = f"{ag} {sn} {ln}".lower()
        if any(x in comb for x in ("septa", "patco", "keystone", "atlantic city", "riverline", "broad street", "market-frankford", "norristown", "darby", "yeadon", "63rd-girard", "angora", "eastwick", "route 101", "route 102", "broad-ridge")):
            return None
        name = f"{ag}:{sn or ln}".strip(":")
        if "staten island" in comb or sn == "SIR":
            return ("subway", "SIR")
        if rt == "1": return ("subway", name)
        if rt == "0": return ("light_rail", name)
        if rt == "2": return ("commuter", name)
        return None

    nyc_lines = extract_ntad_lines(ROOT / ".godot" / "nyc-inputs" / "nyc_ntad_rail.geojson", to_nyc, cls_nyc)
    nyc_segs, nyc_br, nyc_cnt, nyc_max = dedup_and_trace_polylines(nyc_lines, eps=0.65)
    write_rail_csv(ROOT / "tools" / "network-bench" / "out" / "nyc" / "nyc_rail.csv", nyc_segs)
    nyc_path = ROOT / "tools" / "sim-explorer" / "public" / "nyc-compare.json"
    nyc_d = json.load(open(nyc_path, encoding="utf-8"))
    nyc_d["railLines"] = to_json_rail(nyc_segs)
    json.dump(nyc_d, open(nyc_path, "w", encoding="utf-8"), separators=(",", ":"))
    print(f"[NYC] {nyc_br} GTFS branches -> {len(nyc_segs)} locked 8-dir segs {nyc_cnt} | max trunk lines={nyc_max}")

    # --- 3. DALLAS-FORT WORTH ---
    to_dfw = load_to_block_city(ROOT / "tools" / "network-bench" / "out" / "dfw" / "dfw_grid.json")

    def cls_dfw(p):
        rt = str(p.get("route_type", "")).strip()
        sn = (p.get("route_short_name") or "").strip()
        ln = (p.get("route_long_name") or "").strip()
        comb = f"{sn} {ln}".lower()
        if "silver" in comb:
            return None
        name = sn or ln
        if "m-line" in comb: return ("light_rail", "M-Line")
        if "texrail" in comb or "trinity railway" in comb or sn == "TRE" or "a-train" in comb:
            return ("commuter", name)
        if rt == "1": return ("subway", name)
        if rt == "0": return ("light_rail", name)
        if rt == "2": return ("commuter", name)
        return None

    dfw_lines = extract_ntad_lines(ROOT / ".godot" / "dfw-inputs" / "dfw_ntad_rail.geojson", to_dfw, cls_dfw)
    dfw_segs, dfw_br, dfw_cnt, dfw_max = dedup_and_trace_polylines(dfw_lines, eps=0.65)
    write_rail_csv(ROOT / "tools" / "network-bench" / "out" / "dfw" / "dfw_rail.csv", dfw_segs)
    dfw_path = ROOT / "tools" / "sim-explorer" / "public" / "dfw-compare.json"
    dfw_d = json.load(open(dfw_path, encoding="utf-8"))
    dfw_d["railLines"] = to_json_rail(dfw_segs)
    json.dump(dfw_d, open(dfw_path, "w", encoding="utf-8"), separators=(",", ":"))
    print(f"[DFW] {dfw_br} GTFS branches -> {len(dfw_segs)} locked 8-dir segs {dfw_cnt} | max trunk lines={dfw_max}")


if __name__ == "__main__":
    main()
