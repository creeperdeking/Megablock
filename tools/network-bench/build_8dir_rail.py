"""Chain LA OSM passenger rail ways and snap to crisp 8-direction (0/45/90 deg) corridors."""
import json
import math
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RAW = ROOT / "tools" / "age-pyramid" / "data" / "metro" / "rail-raw.json"
GRID = ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"
MM_JSON = ROOT / "tools" / "sim-explorer" / "public" / "la-multimode.json"

KIND_CODE = {"subway": 0, "light_rail": 1, "commuter": 2}


def classify_rail(tags: dict) -> str | None:
    rw = tags.get("railway", "")
    op = (tags.get("operator") or "").lower()
    name = (tags.get("name") or "").lower()
    service = (tags.get("service") or "").lower()
    if service in ("yard", "siding", "spur", "crossover"):
        return None
    if "maintenance" in name or "division " in name or "yard" in name:
        return None
    if rw == "subway":
        if "extension" in name or "phase" in name:
            return None
        return "subway"
    if rw == "light_rail":
        return "light_rail"
    if rw == "rail":
        if "southern california regional rail" in op or "metrolink" in name or "amtrak" in op:
            return "commuter"
        if any(k in name for k in ("orange subdivision", "san gabriel subdivision", "valley subdivision", "ventura subdivision", "river subdivision", "perris valley")):
            return "commuter"
    return None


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

    raw = json.load(open(RAW, encoding="utf-8"))
    ways_by_kind = defaultdict(list)

    for el in raw["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        kind = classify_rail(tags)
        if kind is None:
            continue
        geom = el.get("geometry")
        nodes = el.get("nodes")
        if not geom or not nodes or len(geom) < 2:
            continue
        pts = [to_block(pt["lon"], pt["lat"]) for pt in geom]
        ways_by_kind[kind].append((nodes[0], nodes[-1], pts))

    final_segs: set[tuple[int, int, int, int, int]] = set()
    diag_count = 0
    orth_count = 0

    for kind, items in ways_by_kind.items():
        kcode = KIND_CODE[kind]
        adj = defaultdict(list)
        for idx, (n0, n1, _) in enumerate(items):
            adj[n0].append(idx)
            adj[n1].append(idx)

        used = [False] * len(items)
        # Start chains from degree-1 endpoints first, then any remaining cycles/junctions
        order = [i for i, (n0, n1, _) in enumerate(items) if len(adj[n0]) == 1 or len(adj[n1]) == 1]
        order.extend(i for i in range(len(items)) if not (len(adj[items[i][0]]) == 1 or len(adj[items[i][1]]) == 1))

        for start in order:
            if used[start]:
                continue
            used[start] = True
            n0, n1, pts = items[start]
            chain = list(pts)
            head, tail = n0, n1

            # Extend forward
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

            # Extend backward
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

            simp = simplify_rdp(chain, eps=0.55)
            # Snap simplified vertices to integer block centers and trace 8-dir runs
            snapped = []
            for x, y in simp:
                ix, iy = int(round(x)), int(round(y))
                if not snapped or snapped[-1] != (ix, iy):
                    snapped.append((ix, iy))

            for i in range(len(snapped) - 1):
                ax, ay = snapped[i]
                bx, by = snapped[i + 1]
                for x0, y0, x1, y1 in trace_8dir(ax, ay, bx, by):
                    if not (0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256):
                        continue
                    a, b = ((x0, y0), (x1, y1)) if (x0, y0) < (x1, y1) else ((x1, y1), (x0, y0))
                    final_segs.add((a[0], a[1], b[0], b[1], kcode))

    # Remove tiny 1-block orthogonal corners when a diagonal shortcut of the exact same kind already bridges them
    seg_list = sorted(final_segs)
    for x0, y0, x1, y1, _ in seg_list:
        if x0 != x1 and y0 != y1:
            diag_count += 1
        else:
            orth_count += 1

    mm = json.load(open(MM_JSON, encoding="utf-8"))
    mm["railLines"] = [[x0, y0, x1, y1, k] for (x0, y0, x1, y1, k) in seg_list]
    with open(MM_JSON, "w", encoding="utf-8") as f:
        json.dump(mm, f, separators=(",", ":"))

    pct_diag = 100.0 * diag_count / max(1, diag_count + orth_count)
    print(f"Updated {MM_JSON}: {len(seg_list)} 8-dir rail segments ({pct_diag:.1f}% diagonal, {orth_count} orth / {diag_count} diag)")


if __name__ == "__main__":
    main()
