"""Diagonalize NYC OSM passenger rail and highways to crisp 8-direction (0/45/90 deg) segments in nyc-compare.json."""
import json
import math
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "nyc-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "nyc"
CMP_JSON = ROOT / "tools" / "sim-explorer" / "public" / "nyc-compare.json"

KIND_CODE = {"subway": 0, "light_rail": 1, "commuter": 2}


def load_to_block():
    g = json.load(open(OUT_DIR / "nyc_grid.json"))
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


def chain_and_diagonalize(items: list[tuple[int, int, list[tuple[float, float]]]], eps=0.55):
    adj = defaultdict(list)
    for idx, (n0, n1, _) in enumerate(items):
        adj[n0].append(idx)
        adj[n1].append(idx)
    used = [False] * len(items)
    order = [i for i, (n0, n1, _) in enumerate(items) if len(adj[n0]) == 1 or len(adj[n1]) == 1]
    order.extend(i for i in range(len(items)) if not (len(adj[items[i][0]]) == 1 or len(adj[items[i][1]]) == 1))
    segs = set()
    for start in order:
        if used[start]:
            continue
        used[start] = True
        n0, n1, pts = items[start]
        chain = list(pts)
        head, tail = n0, n1
        while True:
            nxt = next((j for j in adj[tail] if not used[j]), None)
            if nxt is None:
                break
            used[nxt] = True
            jn0, jn1, jpts = items[nxt]
            if jn0 == tail:
                chain.extend(jpts[1:])
                tail = jn1
            else:
                chain.extend(reversed(jpts[:-1]))
                tail = jn0
        while True:
            prv = next((j for j in adj[head] if not used[j]), None)
            if prv is None:
                break
            used[prv] = True
            jn0, jn1, jpts = items[prv]
            if jn1 == head:
                chain = list(jpts[:-1]) + chain
                head = jn0
            else:
                chain = list(reversed(jpts[1:])) + chain
                head = jn1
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
                    a, b = ((x0, y0), (x1, y1)) if (x0, y0) < (x1, y1) else ((x1, y1), (x0, y0))
                    segs.add((a[0], a[1], b[0], b[1]))
    return sorted(segs)


def main():
    to_block = load_to_block()

    # 1. 8-dir Rail
    rail_raw = json.load(open(IN_DIR / "nyc_rail.json", encoding="utf-8"))
    ways_by_kind = defaultdict(list)
    for el in rail_raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        rw = tags.get("railway", "")
        service = (tags.get("service") or "").lower()
        usage = (tags.get("usage") or "").lower()
        op = (tags.get("operator") or "").lower()
        name = (tags.get("name") or "").lower()
        net = (tags.get("network") or "").lower()
        if service in ("yard", "siding", "spur", "crossover") or "yard" in name or "shop" in name or "freight" in name or usage == "freight":
            continue
        kind = None
        if rw == "subway":
            kind = "subway"
        elif rw == "light_rail":
            kind = "light_rail"
        elif rw == "rail":
            if any(k in (op + " " + name + " " + net) for k in ("long island", "lirr", "metro-north", "metro north", "mnr", "nj transit", "new jersey transit", "njt", "amtrak", "northeast corridor", "path", "staten island", "mta", "shore line east", "connecticut")) or usage in ("main", "branch"):
                if any(f in (op + " " + name) for f in ("csx", "norfolk southern", "conrail", "providence and worcester", "ny&a", "new york and atlantic", "morristown")):
                    if not any(p in (op + " " + name + " " + net) for p in ("nj transit", "lirr", "metro-north", "amtrak", "mta")):
                        continue
                kind = "subway" if ("staten island" in (op + " " + name) or "path" in (op + " " + net)) else "commuter"
        if kind is None:
            continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        ways_by_kind[kind].append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom]))

    rail_out = []
    for kind, items in ways_by_kind.items():
        kcode = KIND_CODE[kind]
        for x0, y0, x1, y1 in chain_and_diagonalize(items, eps=0.55):
            rail_out.append([x0, y0, x1, y1, kcode])

    # 2. 8-dir Highways (motorways only, crisp background network!)
    hw_raw = json.load(open(IN_DIR / "nyc_highways.json", encoding="utf-8"))
    hw_items = []
    for el in hw_raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        if tags.get("highway") != "motorway":
            continue
        geom, nodes = el.get("geometry"), el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        hw_items.append((nodes[0], nodes[-1], [to_block(p["lat"], p["lon"]) for p in geom]))
    hw_out = [[x0 + 0.5, y0 + 0.5, x1 + 0.5, y1 + 0.5, 3] for x0, y0, x1, y1 in chain_and_diagonalize(hw_items, eps=0.55)]

    d = json.load(open(CMP_JSON, encoding="utf-8"))
    d["railLines"] = rail_out
    d["highways"] = hw_out
    with open(CMP_JSON, "w", encoding="utf-8") as f:
        json.dump(d, f, separators=(",", ":"))
    print(f"Diagonalized {CMP_JSON}: {len(rail_out)} 8-dir rail segments, {len(hw_out)} 8-dir highway segments ({CMP_JSON.stat().st_size / 1024:.0f} KB)")


if __name__ == "__main__":
    main()
