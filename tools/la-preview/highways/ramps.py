"""Reduce the project's OSM snapshot to directed local access traces. See ../README.md."""
from collections import defaultdict, Counter
import gzip
import hashlib
import json
import math
import re
from geo import OUT, ROOT, pt, inside

RAW = ROOT / "tools/age-pyramid/data/metro/highways-raw.json"


def extract(ways):
    highway = defaultdict(list)
    streets = set()
    links = [defaultdict(list), defaultdict(list)]
    all_links = [set(), set()]
    widths = {}
    for w in ways:
        t = w["tags"]
        kind = t["highway"]
        nodes = w["nodes"]
        if kind not in ("motorway", "motorway_link"):
            streets.update(nodes)
            continue
        if kind == "motorway":
            for i, n in enumerate(nodes):
                highway[n].append((w, i))
            continue
        # At some diamond interchanges (e.g. CA 330 / Highland Avenue)
        # ramp ways continue straight across a minor road outside the
        # extract. Turn pockets in both directions identify the street node.
        turns = t.get("turn:lanes","")
        if {"left","right"} <= set(re.split("[;|]",turns)):
            streets.add(nodes[-1])
        for reverse in (0, 1):
            start, end = nodes[-reverse], nodes[reverse-1]
            all_links[reverse].add(start)
            if t.get("access") in ("private", "no", "customers") or t.get("hov") in ("designated", "customers"):
                continue
            if t.get("hov:lanes") == "designated":
                continue
            lanes = t.get("lanes", "")
            lanes = int(lanes) if lanes.isdigit() else 0
            if t.get("oneway")!="no":
                widths[w["id"]] = lanes or 1
            links[reverse][start].append((end, w, lanes, reverse))
            if t.get("oneway") == "no":
                links[reverse][end].append((start, w, 1, 1-reverse))

    def local(first, entry):
        # Trace from the freeway outwards, backwards for entrances. Keep a
        # single path per freeway throat even where the ramp fans into turns.
        stack = [(first, 0, (), 2, False)]
        choices = []
        while stack:
            (n, way, lanes, rev), distance, ids, width, tagged = stack.pop()
            if way["id"] in ids or n in highway:
                continue
            coords = [pt(**p) for p in way["geometry"]]
            distance += sum(math.dist(a,b) for a,b in zip(coords, coords[1:]))
            if distance*384 > 3500:
                continue
            ids += (way["id"],)
            width = min(width, lanes or 1)
            tagged |= lanes > 0
            if n in streets or n not in all_links[entry]:
                # Secondary and smaller roads were not included in the extract.
                choices.append((n not in streets, distance, coords[rev-1], width if tagged else 0.5, ids))
            else:
                stack.extend((edge, distance, ids, width, tagged) for edge in links[entry][n])
        return min(choices) if choices else None

    for n, main in highway.items():
        for entry in (0, 1):
            direct = n in streets and len(main)==1 and main[0][1] == (0 if entry else len(main[0][0]["nodes"])-1)
            if not links[entry][n] and not direct:
                continue
            for w, i in main:
                t = w["tags"]
                ref = t.get("ref", "").split(";")[0]
                route = re.search(r"\d+", ref)
                if (not route or t.get("hov")=="designated" or t.get("access")=="customers"
                        or any(s in ref for s in ("EXPR", "Truck", "HOV", "Hist", "ALT"))):
                    continue
                points = w["geometry"]
                center = pt(**points[i])
                a = pt(**points[max(i-2,0)])
                b = pt(**points[min(len(points)-1,i+2)])
                heading = [b[0]-a[0], b[1]-a[1]]
                if direct and inside(center):
                    yield [int(route[0]), center, heading, center, entry, 1, [w["id"]], "end", [1]]
                for first in links[entry][n]:
                    result = local(first, entry)
                    if result:
                        inferred, _, pos, width, ids = result
                        if inside(pos):
                            yield [int(route[0]), center, heading, pos, entry, width, ids, "inferred" if inferred else "street",
                                   [widths.get(k, 2) for k in ids]]
                break


if __name__ == "__main__":
    raw = RAW.read_bytes()
    if hashlib.sha256(raw).hexdigest() != "f6d9192df8afe5c25a269f29c5e56902513563f153c4fa963ccfc9fb81771ab3":
        raise ValueError("Unexpected Overpass snapshot")
    rows = list(extract(json.loads(raw)["elements"]))
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT/"ramps.json.gz").write_bytes(gzip.compress(json.dumps(rows, separators=(",",":")).encode(),mtime=0))
    print(len(rows), Counter(r[7] for r in rows), Counter(r[5] for r in rows))
    print(Counter(r[0] for r in rows))
