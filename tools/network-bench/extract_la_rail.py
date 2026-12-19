"""Extract real LA Metro Subway, Light Rail, and Metrolink Commuter Rail links from rail-raw.json."""
import csv
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RAW = ROOT / "tools" / "age-pyramid" / "data" / "metro" / "rail-raw.json"
GRID = ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"
OUT = Path(__file__).resolve().parent / "out" / "la_rail.csv"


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
            return None  # exclude under-construction 2026 extensions for 2019 baseline
        return "subway"
    if rw == "light_rail":
        return "light_rail"
    if rw == "rail":
        # Passenger commuter rail: Metrolink (SCRRA) + Amtrak Surfliner shared corridors
        if "southern california regional rail" in op or "metrolink" in name or "amtrak" in op:
            return "commuter"
        if any(k in name for k in ("orange subdivision", "san gabriel subdivision", "valley subdivision", "ventura subdivision", "river subdivision", "perris valley")):
            return "commuter"
    return None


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

    d = json.load(open(RAW, encoding="utf-8"))
    # Collect unique block-to-block rail edges by kind (allowing 8-direction adjacent block steps)
    edges: dict[tuple[str, int, int, int, int], str] = {}
    counts = {"subway": 0, "light_rail": 0, "commuter": 0}

    for el in d["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        kind = classify_rail(tags)
        if kind is None:
            continue
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        counts[kind] += 1
        line_name = (tags.get("name") or kind).strip()

        pts = [to_block(pt["lon"], pt["lat"]) for pt in geom]
        for i in range(len(pts) - 1):
            x0, y0 = pts[i]
            x1, y1 = pts[i + 1]
            steps = max(1, int(math.ceil(math.hypot(x1 - x0, y1 - y0) / 0.25)))
            pbx, pby = int(math.floor(x0)), int(math.floor(y0))
            for s in range(1, steps + 1):
                t = s / steps
                bx = int(math.floor(x0 + (x1 - x0) * t))
                by = int(math.floor(y0 + (y1 - y0) * t))
                if bx == pbx and by == pby:
                    continue
                if 0 <= pbx < 256 and 0 <= pby < 256 and 0 <= bx < 256 and 0 <= by < 256:
                    a, b = ((pbx, pby), (bx, by)) if (pbx, pby) < (bx, by) else ((bx, by), (pbx, pby))
                    edges[(kind, a[0], a[1], b[0], b[1])] = line_name
                pbx, pby = bx, by

    OUT.parent.mkdir(parents=True, exist_ok=True)
    by_kind = {"subway": 0, "light_rail": 0, "commuter": 0}
    with open(OUT, "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["kind", "bx0", "by0", "bx1", "by1", "name"])
        for (kind, x0, y0, x1, y1), name in sorted(edges.items()):
            by_kind[kind] += 1
            w.writerow([kind, x0, y0, x1, y1, name])

    print(f"Extracted LA passenger rail ways: {counts}")
    print(f"Unique block-to-block rail edges: {by_kind} -> {OUT}")


if __name__ == "__main__":
    main()
