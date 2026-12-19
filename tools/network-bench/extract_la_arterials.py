"""Extract real LA primary/trunk arterial block-face crossings from OSM highways-raw.json."""
import csv
import json
import math
import re
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RAW = ROOT / "tools" / "age-pyramid" / "data" / "metro" / "highways-raw.json"
GRID = ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"
OUT = Path(__file__).resolve().parent / "out" / "la_arterials.csv"


def parse_lanes(tags: dict) -> tuple[float, bool]:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1")
    is_trunk = tags.get("highway") == "trunk"
    if m:
        n = int(m.group(0))
        if oneway:
            return float(max(1, min(5, n))), True
        return float(max(1, min(4, round(n / 2.0)))), False
    # Sensible LA defaults when lanes tag is missing
    if oneway:
        return (3.0 if is_trunk else 2.0), True
    return (3.0 if is_trunk else 2.0), False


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
    data = json.load(open(RAW, encoding="utf-8"))
    elements = data["elements"]

    # Track per (face, road_name): max oneway-pair lanes (or two-way lanes) and whether trunk
    # face key: (bx0, by0, bx1, by1) with (bx0,by0) < (bx1,by1)
    face_roads: dict[tuple[int, int, int, int], dict[str, list]] = defaultdict(dict)
    ways_used = 0

    for el in elements:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        hw = tags.get("highway")
        if hw not in ("primary", "trunk"):
            continue
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        ways_used += 1
        lanes_per_dir, oneway = parse_lanes(tags)
        is_trunk = hw == "trunk"
        name = (tags.get("name") or tags.get("ref") or f"unnamed_{hw}").strip()

        pts = [to_block(pt["lon"], pt["lat"]) for pt in geom]
        for i in range(len(pts) - 1):
            x0, y0 = pts[i]
            x1, y1 = pts[i + 1]
            # Sample at ~0.15-block increments so no orthogonal block boundary is skipped
            steps = max(1, int(math.ceil(math.hypot(x1 - x0, y1 - y0) / 0.15)))
            prev_bx = int(math.floor(x0))
            prev_by = int(math.floor(y0))
            for s in range(1, steps + 1):
                t = s / steps
                bx = int(math.floor(x0 + (x1 - x0) * t))
                by = int(math.floor(y0 + (y1 - y0) * t))
                if bx == prev_bx and by == prev_by:
                    continue
                if 0 <= prev_bx < 256 and 0 <= prev_by < 256 and 0 <= bx < 256 and 0 <= by < 256:
                    # Only record orthogonal crossings; if diagonal corner step, decompose via one orthogonal step
                    crossings = []
                    if abs(bx - prev_bx) + abs(by - prev_by) == 1:
                        crossings.append((prev_bx, prev_by, bx, by))
                    elif abs(bx - prev_bx) == 1 and abs(by - prev_by) == 1:
                        crossings.append((prev_bx, prev_by, bx, prev_by))
                        crossings.append((bx, prev_by, bx, by))
                    for a0, b0, a1, b1 in crossings:
                        key = (a0, b0, a1, b1) if (a0, b0) < (a1, b1) else (a1, b1, a0, b0)
                        rec = face_roads[key].get(name)
                        if rec is None:
                            face_roads[key][name] = [lanes_per_dir, is_trunk]
                        else:
                            if lanes_per_dir > rec[0]:
                                rec[0] = lanes_per_dir
                            if is_trunk:
                                rec[1] = True
                prev_bx, prev_by = bx, by

    OUT.parent.mkdir(parents=True, exist_ok=True)
    trunk_faces = 0
    total_lanes = 0.0
    with open(OUT, "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "speed_kmh", "kind"])
        for (bx0, by0, bx1, by1), rmap in sorted(face_roads.items()):
            lanes = min(6.0, sum(v[0] for v in rmap.values()))
            any_trunk = any(v[1] for v in rmap.values())
            speed = 58.0 if any_trunk else 48.0
            if any_trunk:
                trunk_faces += 1
            total_lanes += lanes
            w.writerow([bx0, by0, bx1, by1, f"{lanes:.1f}", f"{speed:.0f}", "trunk" if any_trunk else "primary"])

    print(f"Processed {ways_used:,} OSM primary/trunk ways -> {len(face_roads):,} arterial block faces ({trunk_faces:,} trunk).")
    print(f"Average arterial lanes/dir per arterial face: {total_lanes / max(1, len(face_roads)):.2f}")
    print(f"Wrote {OUT}")


if __name__ == "__main__":
    main()
