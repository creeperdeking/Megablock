"""Generate the Los Angeles 2019 highway-only candidate in the preview output folder."""
import base64
from collections import Counter
import json
import math
import struct
from design import check, draw, load, plus
from geo import HERE, OUT, ROOT
from turns import restricted, boost, heavy


def connections(p, arms):
    codes = {f"{k}{h}" for k in arms for h in arms if h > k and h-k != 4}
    if p in restricted:
        assert set(restricted[p].split()) <= codes, (p, codes)
        codes = set(restricted[p].split())
    assert set(heavy.get(p, "").split()) <= set(boost.get(p, "").split()) <= codes, p
    turns = []
    for c in sorted(codes):
        f, t = map(int,c)
        width = 3 if c in heavy.get(p, "").split() else 2 if c in boost.get(p, "").split() else 1
        width = min(width, arms[f][1], arms[t][1])
        turns.extend([{"from": f, "to": t, "lanes": width}, {"from": t, "to": f, "lanes": width}])
    assert turns and all(any(t["from"] == k for t in turns) or (k+4)%8 in arms for k in arms), p
    return dict(x=p[0]*128, y=p[1]*128, kind="Connected", turns=turns)


def build():
    if not __debug__:
        raise RuntimeError("Run without -O so the geometry checks are active.")
    plans = load()
    routes, adjacency = draw(plans)
    check(routes, adjacency)
    terrain = (ROOT / "data/terrain/elevation-half.bin").read_bytes()
    heights = struct.unpack("<263169h", terrain)
    assert all(heights[y*513+x] > 0 for x,y in adjacency), "Highway below sea level"
    anchors = Counter(p for plan in plans.values() for p,*_ in plan)
    for p, arms in adjacency.items():
        assert len(arms) < 3 or anchors[p] >= 2, f"Unplanned junction at {p}"

    # Preserve insertion order for stable node IDs. Collapse only straight runs with equal lanes.
    def vertex(p):
        arms = adjacency[p]
        return len(arms) != 2 or (min(arms)+4)%8 not in arms or len(set(n for r,n in arms.values())) != 1

    ids = {p:i for i,p in enumerate(filter(vertex, adjacency))}
    nodes = [dict(id=i, x=x*128, y=y*128) for (x,y),i in ids.items()]
    edges, labels, junctions = [], [], []
    totals = Counter()
    for p, idx in ids.items():
        for k, (name, lanes) in sorted(adjacency[p].items()):
            q = plus(p,k)
            while q not in ids:
                q = plus(q,k)
            if ids[q] < idx:
                continue
            edge = {"from": idx, "to": ids[q], "kind": "Highway"}
            assert 2 <= lanes <= 7
            if lanes != 3:
                edge["lanes"] = dict(forward=lanes, reverse=lanes)
            edges.append(edge)
            labels.append([name,p,q,lanes])
            totals[lanes] += math.dist(p,q)*.384
        if len(adjacency[p]) >= 3:
            junctions.append(connections(p, adjacency[p]))
    assert set(restricted.keys() | boost.keys() | heavy.keys()) <= {p for p in ids if len(adjacency[p]) >= 3}
    assert (len(nodes),len(edges),len(junctions)) == (768,819,84)
    meters = base64.b64encode(struct.pack("<263169f", *heights)).decode("ascii")
    doc = dict(displaced=dict(people=0,positions=0), version=2, width=65536, height=65536,
               year=2019, placements=[], traffic=json.loads((HERE / "traffic.json").read_bytes()),
               halfBlockAltitudes=dict(step=128, columns=513, rows=513, meters=meters),
               infrastructure=dict(nodes=nodes, edges=edges, junctions=junctions))
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "candidate.json").write_text(json.dumps(doc), encoding="utf8")
    (OUT / "sections.json").write_text(json.dumps(labels), encoding="utf8")
    print("Nodes, edges, interchanges:",len(nodes),len(edges),len(junctions))
    print("km",round(sum(totals.values()),2),"km by lane count",{n:round(v) for n,v in totals.items()})
    print("Turns by lane count",Counter(t["lanes"] for j in junctions for t in j["turns"]))


if __name__ == "__main__":
    build()
