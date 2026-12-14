"""Project the frozen OpenStreetMap motorway extract onto the game half-block grid."""
from collections import defaultdict
import gzip
import json
import math
from pathlib import Path
import re
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
OUT = HERE.parent / "out/highways"
GRID = json.loads((ROOT / "tools/age-pyramid/src/metroGrid.json").read_bytes())
assert GRID["columns"] == GRID["rows"] == 256 and GRID["meters"] == 768


def pt(lat, lon):
    east = (lon - GRID["centerLon"]) * GRID["lonScale"]
    north = (lat - GRID["centerLat"]) * GRID["latScale"]
    return tuple(256 + (east * GRID[t+"East"] + north * GRID[t+"North"]) / (768 * 384)
                 for t in ("col", "row"))


def ll(x, y):
    return (GRID["centerLat"] + ((x-256)*GRID["colNorth"] + (y-256)*GRID["rowNorth"]) / 2 / GRID["latScale"],
            GRID["centerLon"] + ((x-256)*GRID["colEast"] + (y-256)*GRID["rowEast"]) / 2 / GRID["lonScale"])


def inside(p):
    return min(p) >= 0 and max(p) <= 512


def length(points):
    return sum(math.dist(a, b) for a, b in zip(points, points[1:]))


def extract(raw):
    """Keep Overpass way order. Chain resolution depends on the order at forks."""
    for way in raw["elements"]:
        tags = way.get("tags", {})
        if tags.get("highway") == "motorway":
            yield [tags.get("ref", ""), tags.get("lanes", "0"),
                   way["nodes"][0], way["nodes"][-1],
                   [[p["lat"], p["lon"]] for p in way["geometry"]]]


def process():
    with gzip.open(HERE / "motorways.json.gz", "rt", encoding="utf8") as file:
        rows = json.load(file)
    groups = defaultdict(list)
    for ref, lanes, start, end, points in rows:
        ref = ref.split(";")[0]
        if any(tag in ref for tag in ("EXPR", "Truck", "HOV", "Hist", "ALT")):
            continue
        number = re.search(r"\d+", ref)
        if not number:
            continue
        path = [pt(*p) for p in points]
        if any(map(inside, path)):
            groups[int(number[0])].append((start, end, path, int(lanes.split(";")[0])))

    data = {}
    for number, ways in sorted(groups.items()):
        starts = {way[0]: i for i, way in enumerate(ways)}
        ends = {way[1]: i for i, way in enumerate(ways)}
        lines, used = [], set()
        for i in range(len(ways)):
            if i in used:
                continue
            used.add(i)
            seq = [i]
            while (j := starts.get(ways[seq[-1]][1])) is not None and j not in used:
                seq.append(j)
                used.add(j)
            while (j := ends.get(ways[seq[0]][0])) is not None and j not in used:
                seq.insert(0, j)
                used.add(j)
            points, widths = [], []
            for j in seq:
                _, _, segment, width = ways[j]
                points.extend(segment if not points else segment[1:])
                widths.extend([width] * (len(segment)-1))
            lines.append([length(points), points, widths])
        data[number] = sorted(lines, reverse=True)
    return data


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    if len(sys.argv) > 1:
        raw = json.loads(Path(sys.argv[1]).read_bytes())
        payload = json.dumps(list(extract(raw)), separators=(",", ":")).encode()
        target = OUT / "motorways.json.gz"
        target.write_bytes(gzip.compress(payload, mtime=0))
        print(target, "matches bundled extract:", payload == gzip.decompress((HERE / target.name).read_bytes()))
    else:
        data = process()
        (OUT / "lines.json").write_text(json.dumps(data), encoding="utf8")
        for route, lines in data.items():
            print(route, " ".join(f"{distance:.0f} steps {path[0]} to {path[-1]}"
                                  for distance, path, _ in lines if distance > 4))
