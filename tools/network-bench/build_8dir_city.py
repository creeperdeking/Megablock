"""Unified 8-direction diagonalizer for NYC & DFW: produces crisp single-centerline highways (with UE flow & v/c),
major arterial boulevards (with UE flow & v/c), and passenger rail lines matching LA's visual style."""
import json
import math
import re
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
KIND_CODE = {"subway": 0, "light_rail": 1, "commuter": 2}


def parse_lanes(tags: dict, default_lanes: float) -> float:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1") or tags.get("highway") == "motorway"
    if m:
        n = int(m.group(0))
        return float(max(1, min(6, n))) if oneway else float(max(1, min(5, round(n / 2.0))))
    return default_lanes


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


def collapse_parallel_carriageways(segs_meta: dict[tuple[int, int, int, int], list], by_name: dict[tuple[int, int, int, int], set[str]] | None = None):
    """Collapse OSM dual-carriageway parallel lines (1 block apart in perpendicular direction with same orientation/name)."""
    kept = {}
    # Sort deterministically so one canonical side always wins
    for key in sorted(segs_meta.keys()):
        x0, y0, x1, y1 = key
        dx, dy = x1 - x0, y1 - y0
        # Perpendicular unit offsets (checking 1-block parallel duplicate)
        if dx == 1 and dy == 0:
            nbrs = [(x0, y0 - 1, x1, y1 - 1), (x0, y0 + 1, x1, y1 + 1)]
        elif dx == 0 and dy == 1:
            nbrs = [(x0 - 1, y0, x1 - 1, y1), (x0 + 1, y0, x1 + 1, y1)]
        elif dx == 1 and dy == 1:
            nbrs = [(x0 + 1, y0, x1 + 1, y1), (x0 - 1, y0, x1 - 1, y1), (x0, y0 + 1, x1, y1 + 1), (x0, y0 - 1, x1, y1 - 1)]
        else:  # (1, -1)
            nbrs = [(x0 + 1, y0, x1 + 1, y1), (x0 - 1, y0, x1 - 1, y1), (x0, y0 + 1, x1, y1 + 1), (x0, y0 - 1, x1, y1 - 1)]
        dup_of = None
        names_k = by_name[key] if by_name else None
        for nb in nbrs:
            if nb in kept:
                if names_k is None or not names_k or (by_name and (names_k & by_name[nb])):
                    dup_of = nb
                    break
        if dup_of is not None:
            # Merge max lanes / trunk flag onto the surviving centerline
            if segs_meta[key][0] > kept[dup_of][0]:
                kept[dup_of][0] = segs_meta[key][0]
            if len(segs_meta[key]) > 1 and segs_meta[key][1]:
                kept[dup_of][1] = True
            if by_name:
                by_name[dup_of] |= names_k
        else:
            kept[key] = list(segs_meta[key])
    return kept


def chain_named_ways(ways_by_name: dict[str, list], eps=0.60, collapse_same_name=True):
    seg_meta: dict[tuple[int, int, int, int], list] = {}
    seg_names: dict[tuple[int, int, int, int], set[str]] = defaultdict(set)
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
            max_lanes, any_flag = lanes, flag
            while True:
                nxt = next((j for j in adj[tail] if not used[j]), None)
                if nxt is None:
                    break
                used[nxt] = True
                a, b, p2, l2, f2 = items[nxt]
                if l2 > max_lanes: max_lanes = l2
                if f2: any_flag = True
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
                a, b, p2, l2, f2 = items[prv]
                if l2 > max_lanes: max_lanes = l2
                if f2: any_flag = True
                if b == head:
                    chain = list(p2[:-1]) + chain
                    head = a
                else:
                    chain = list(reversed(p2[1:])) + chain
                    head = b
            simp = simplify_rdp(chain, eps=eps)
            snapped = []
            for x, y in simp:
                ix, iy = int(round(x)), int(round(y))
                if not snapped or snapped[-1] != (ix, iy):
                    snapped.append((ix, iy))
            for i in range(len(snapped) - 1):
                ax, ay = snapped[i]
                bx, by = snapped[i + 1]
                for x0, y0, x1, y1 in trace_8dir(ax, ay, bx, by):
                    if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                        key = (x0, y0, x1, y1) if (x0, y0) < (x1, y1) else (x1, y1, x0, y0)
                        if key not in seg_meta:
                            seg_meta[key] = [max_lanes, any_flag]
                        else:
                            if max_lanes > seg_meta[key][0]: seg_meta[key][0] = max_lanes
                            if any_flag: seg_meta[key][1] = True
                        if not name.startswith("unnamed_"):
                            seg_names[key].add(name)
    if collapse_same_name:
        seg_meta = collapse_parallel_carriageways(seg_meta, seg_names)
    return seg_meta


def load_to_block(grid_path: Path):
    g = json.load(open(grid_path))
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


def classify_nyc_rail(tags: dict) -> str | None:
    rw = tags.get("railway", "")
    service = (tags.get("service") or "").lower()
    usage = (tags.get("usage") or "").lower()
    op = (tags.get("operator") or "").lower()
    name = (tags.get("name") or "").lower()
    net = (tags.get("network") or "").lower()
    if service in ("yard", "siding", "spur", "crossover") or "yard" in name or "shop" in name or "freight" in name or usage == "freight":
        return None
    if rw == "subway":
        return "subway"
    if rw == "light_rail":
        return "light_rail"
    if rw == "rail":
        if any(k in (op + " " + name + " " + net) for k in ("long island", "lirr", "metro-north", "metro north", "mnr", "nj transit", "new jersey transit", "njt", "amtrak", "northeast corridor", "path", "staten island", "mta", "shore line east", "connecticut")) or usage in ("main", "branch"):
            if any(f in (op + " " + name) for f in ("csx", "norfolk southern", "conrail", "providence and worcester", "ny&a", "new york and atlantic", "morristown")):
                if not any(p in (op + " " + name + " " + net) for p in ("nj transit", "lirr", "metro-north", "amtrak", "mta")):
                    return None
            return "subway" if ("staten island" in (op + " " + name) or "path" in (op + " " + net)) else "commuter"
    return None


def build_dfw_rel_map(elements: list[dict]) -> dict[int, str]:
    way_kind = {}
    for el in elements:
        if el.get("type") != "relation":
            continue
        tags = el.get("tags") or {}
        rt = (tags.get("route") or "").lower()
        nm = (tags.get("name") or tags.get("ref") or "").lower()
        op = (tags.get("operator") or "").lower()
        comb = f"{nm} {op}"
        if any(x in comb for x in ("amtrak", "texas eagle", "heartland", "silver line")):
            continue
        kind = None
        if rt == "subway": kind = "subway"
        elif rt in ("light_rail", "tram") and "skylink" not in comb and "airport" not in nm: kind = "light_rail"
        elif rt == "train" and any(k in comb for k in ("trinity", "tre", "texrail", "a-train", "dcta", "denton")): kind = "commuter"
        if kind:
            for mem in el.get("members") or []:
                if mem.get("type") == "way":
                    way_kind[mem["ref"]] = kind
    return way_kind


def classify_dfw_rail(tags: dict, rel_kind: str | None) -> str | None:
    rw = tags.get("railway", "")
    service = (tags.get("service") or "").lower()
    usage = (tags.get("usage") or "").lower()
    op = (tags.get("operator") or "").lower()
    name = (tags.get("name") or "").lower()
    net = (tags.get("network") or "").lower()
    comb = f"{op} {name} {net}"
    if service in ("yard", "siding", "spur", "crossover") or "yard" in name or "shop" in name or "freight" in name or usage == "freight":
        return None
    if rel_kind is not None:
        return rel_kind
    if rw == "subway": return "subway"
    if rw in ("light_rail", "tram"):
        if "skylink" in comb or "airtrain" in comb or "airport" in name: return None
        return "light_rail"
    if rw == "rail":
        if any(k in comb for k in ("trinity railway", "tre ", " tre", "texrail", "trinity metro", "dcta", "a-train", "denton county transportation")):
            return "commuter"
        if "dart" in comb and "freight" not in comb and "silver" not in comb:
            return "light_rail"
    return None


def process_city(city: str):
    in_dir = ROOT / ".godot" / f"{city}-inputs"
    out_dir = Path(__file__).resolve().parent / "out" / city
    cmp_json = ROOT / "tools" / "sim-explorer" / "public" / f"{city}-compare.json"
    to_block = load_to_block(out_dir / f"{city}_grid.json")
    d = json.load(open(cmp_json, encoding="utf-8"))

    # Spatial index of simulated UE highway links -> (lanes, flow, vc)
    hw_grid = defaultdict(list)
    for rec in d["highways"]:
        x0, y0, x1, y1 = rec[0], rec[1], rec[2], rec[3]
        lanes = rec[4] if len(rec) > 4 else 3.0
        flow = rec[5] if len(rec) > 5 else 0.0
        vc = rec[6] if len(rec) > 6 else 0.0
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        bx, by = int(mx), int(my)
        hw_grid[(bx, by)].append((mx, my, lanes, flow, vc))

    def lookup_hw_ue(x0: float, y0: float, x1: float, y1: float, fallback_lanes: float):
        mx, my = 0.5 * (x0 + x1), 0.5 * (y0 + y1)
        cx, cy = int(mx), int(my)
        best = None
        best_d2 = 9.0  # within 3 blocks
        for oy in range(-2, 3):
            for ox in range(-2, 3):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    d2 = (hx - mx) ** 2 + (hy - my) ** 2
                    if d2 < best_d2:
                        best_d2 = d2
                        best = (hl, hf, hvc)
        if best is None:
            return fallback_lanes, 0.0, 0.0
        # Take max v/c in 1-block neighborhood so busy corridors stay crisp
        max_f, max_vc = best[1], best[2]
        for oy in (-1, 0, 1):
            for ox in (-1, 0, 1):
                for hx, hy, hl, hf, hvc in hw_grid.get((cx + ox, cy + oy), ()):
                    if (hx - mx) ** 2 + (hy - my) ** 2 <= 1.5 and hvc > max_vc:
                        max_vc = hvc
                        max_f = hf
        return max(fallback_lanes, best[0]), max_f, max_vc

    # 1. Single-centerline 8-dir Highways with real UE (lanes, flow, vc)
    hw_raw = json.load(open(in_dir / f"{city}_highways.json", encoding="utf-8"))
    hw_by_name = defaultdict(list)
    for el in hw_raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        if tags.get("highway") != "motorway":
            continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        nm = (tags.get("ref") or tags.get("name") or "unnamed_mw").split(";")[0].strip()
        hw_by_name[nm].append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom], parse_lanes(tags, 3.0), True))
    hw_segs = chain_named_ways(hw_by_name, eps=0.65, collapse_same_name=True)
    hw_out = []
    for (x0, y0, x1, y1), (lanes, _) in sorted(hw_segs.items()):
        fx0, fy0, fx1, fy1 = x0 + 0.5, y0 + 0.5, x1 + 0.5, y1 + 0.5
        ul, uf, uvc = lookup_hw_ue(fx0, fy0, fx1, fy1, lanes)
        hw_out.append([fx0, fy0, fx1, fy1, round(ul, 1), round(uf), round(uvc, 2)])

    # 2. Crisp 8-dir Major Arterials (arterialRoads) with real UE (lanes, isTrunk, flow, vc)
    b2z = {(b[0], b[1]): b[2] for b in d["blocks"]}
    coord_to_z = {(round(z["cx"], 2), round(z["cy"], 2)): z["id"] for z in d["zones"]}
    art_edge_stats = {}
    z_art_flow, z_art_vc = defaultdict(list), defaultdict(list)
    for rec in d.get("arterials", []):
        x0, y0, x1, y1, bf, bvc = rec[0], rec[1], rec[2], rec[3], rec[4], rec[5]
        u = coord_to_z.get((round(x0, 2), round(y0, 2)))
        v = coord_to_z.get((round(x1, 2), round(y1, 2)))
        if u is not None and v is not None:
            key = (u, v) if u < v else (v, u)
            art_edge_stats[key] = (bf, bvc)
            for node in (u, v):
                z_art_flow[node].append(bf)
                z_art_vc[node].append(bvc)

    def zone_near(gx: int, gy: int):
        for ox, oy in ((0, 0), (-1, 0), (0, -1), (-1, -1)):
            z = b2z.get((gx + ox, gy + oy))
            if z is not None:
                return z
        return None

    art_raw = json.load(open(in_dir / f"{city}_arterials.json", encoding="utf-8"))
    art_by_name = defaultdict(list)
    for el in art_raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        hw = tags.get("highway")
        if hw not in ("primary", "trunk"):
            continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        nm = (tags.get("name") or tags.get("ref") or f"unnamed_{hw}").split(";")[0].strip()
        is_trunk = hw == "trunk"
        art_by_name[nm].append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom], parse_lanes(tags, 2.5 if is_trunk else 2.0), is_trunk))
    art_segs = chain_named_ways(art_by_name, eps=0.60, collapse_same_name=True)
    art_roads_out = []
    for (x0, y0, x1, y1), (lanes, is_trunk) in sorted(art_segs.items()):
        z0 = zone_near(x0, y0)
        z1 = zone_near(x1, y1)
        if z0 is None and z1 is None:
            continue
        bf = bvc = 0.0
        if z0 is not None and z1 is not None and z0 != z1:
            key = (z0, z1) if z0 < z1 else (z1, z0)
            if key in art_edge_stats:
                bf, bvc = art_edge_stats[key]
        if bf == 0.0:
            zz = z0 if z0 is not None else z1
            if zz in z_art_flow:
                bf = sum(z_art_flow[zz]) / len(z_art_flow[zz])
                bvc = sum(z_art_vc[zz]) / len(z_art_vc[zz])
        art_roads_out.append([x0, y0, x1, y1, round(lanes, 1), 1 if is_trunk else 0, round(bf), round(bvc, 2)])

    # 3. Crisp 8-dir Passenger Rail (with parallel dual-track collapse per kind!)
    rail_raw = json.load(open(in_dir / f"{city}_rail.json", encoding="utf-8"))
    rel_map = build_dfw_rel_map(rail_raw["elements"]) if city == "dfw" else {}
    rail_by_kind = defaultdict(lambda: defaultdict(list))
    for el in rail_raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        kind = classify_dfw_rail(tags, rel_map.get(el.get("id"))) if city == "dfw" else classify_nyc_rail(tags)
        if kind is None:
            continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        nm = (tags.get("name") or tags.get("operator") or kind).strip()
        rail_by_kind[kind][nm].append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom], 1.0, False))
    rail_out = []
    for kind, named in rail_by_kind.items():
        kcode = KIND_CODE[kind]
        segs = chain_named_ways(named, eps=0.55, collapse_same_name=True)
        for (x0, y0, x1, y1) in sorted(segs.keys()):
            rail_out.append([x0, y0, x1, y1, kcode])

    d["highways"] = hw_out
    d["arterialRoads"] = art_roads_out
    d["railLines"] = rail_out
    with open(cmp_json, "w", encoding="utf-8") as f:
        json.dump(d, f, separators=(",", ":"))
    print(f"[{city.upper()}] {cmp_json.name}: {len(hw_out):,} highways (w/ UE v/c), {len(art_roads_out):,} arterials (w/ UE v/c), {len(rail_out):,} rail segs ({cmp_json.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    cities = sys.argv[1:] if len(sys.argv) > 1 else ["nyc", "dfw"]
    for c in cities:
        process_city(c)
