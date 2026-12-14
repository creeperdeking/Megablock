"""Snap corridors to player-drawable steps and keep the layout's junction headings."""
from collections import defaultdict
import heapq
import math
from axes import guides, samples
from geo import HERE, inside, length

DIRS = [(1,0), (1,1), (0,1), (-1,1), (-1,0), (-1,-1), (0,-1), (1,-1)]


def plus(p, heading):
    dx, dy = DIRS[heading]
    return p[0]+dx, p[1]+dy


def direct(p, q):
    return int(round(math.atan2(q[1]-p[1], q[0]-p[0])*4/math.pi)) % 8


def route(p, q, guide, first=None, last=None):
    points = guide or [(p[0]+(q[0]-p[0])*i/20, p[1]+(q[1]-p[1])*i/20) for i in range(21)]
    distance = {}
    for x, y in points + [p, q]:
        for u in range(round(x)-2, round(x)+3):
            for v in range(round(y)-2, round(y)+3):
                d2 = (x-u)**2 + (y-v)**2
                if d2 < distance.get((u,v), 9) and inside((u,v)):
                    distance[u,v] = d2

    # Shortest path by position and incoming heading. Penalise deviations and sharp bends.
    costs = {(p,-1): 0}
    todo = [(0,p,-1)]
    back = {}
    while todo:
        cost, pos, heading = heapq.heappop(todo)
        if cost > costs[pos,heading]:
            continue
        if pos == q and (last is None or heading == last):
            path = []
            while heading != -1:
                path.append(pos)
                pos, heading = back[pos,heading]
            return [p] + path[::-1]
        for k in range(8):
            if heading < 0 and first is not None and k != first:
                continue
            step = plus(pos, k)
            if step not in distance or step == p or (step == q and last is not None and k != last):
                continue
            angle = min(abs(k-heading), 8-abs(k-heading)) if heading >= 0 else 0
            if angle > 2:
                continue
            weight = cost + (.36+distance[step])*(1.414 if k%2 else 1) + (0,2.4,28)[angle]
            if weight < costs.get((step,k), 1e9):
                costs[step,k] = weight
                back[step,k] = pos,heading
                heapq.heappush(todo, (weight,step,k))
    raise ValueError(f"No route between {p} and {q} with headings {first} and {last}")


def load():
    plans = {}
    for row in (HERE / "layout.txt").read_text(encoding="utf8").splitlines():
        if not row.strip():
            continue
        name, *via = row.split()
        plan = []
        for token in via:
            point, _, heading = token.partition(":")
            xy, _, lanes = point.partition("/")
            headings = (heading * 2 if len(heading) == 1 else heading) or "--"
            entry, exit_ = [None if c == "-" else int(c) for c in headings]
            plan.append((tuple(map(int, xy.split(","))), int(lanes) if lanes else None, entry, exit_))
        plans[name] = plan
    return plans


def draw(plans):
    axes = guides()
    adjacency = defaultdict(dict)
    routes = {}
    crossed = {}
    for name, plan in plans.items():
        guide = [(x,y) for x,y,*_ in samples(*axes[name])] if name in axes else []
        ends = [min(range(len(guide)), key=lambda i: math.dist(guide[i], p)) if guide else 0
                for p,*_ in plan]
        path = []
        for i, ((p,n,_,first),(q,_,last,_)) in enumerate(zip(plan, plan[1:])):
            track = route(p, q, guide[ends[i]:ends[i+1]+1], first, last)
            path.extend(track[:-1])
            for v, w in zip(track, track[1:]):
                k = direct(v,w)
                if k%2:
                    center = (v[0]+w[0], v[1]+w[1])
                    if center in crossed:
                        print("X", v, w, name, crossed[center])
                    crossed[center] = name
                if k in adjacency[v]:
                    raise ValueError(f"Duplicate step {v} to {w} on {name}")
                adjacency[v][k] = adjacency[w][(k+4)%8] = (name,n)
        routes[name] = path + [plan[-1][0]]
    return routes, adjacency


def check(routes, adjacency):
    for name, path in routes.items():
        assert len(set(path)) == len(path), f"Loop on {name}"
        for v, w, z in zip(path, path[1:], path[2:]):
            assert (direct(v,w)-direct(w,z)) % 8 in (0,1,7), (name,w)
    assert sum(map(len, adjacency.values())) == 2*sum(len(p)-1 for p in routes.values())


if __name__ == "__main__":
    routes, adjacency = draw(load())
    check(routes, adjacency)
    for p, arms in sorted(adjacency.items(), key=lambda item: item[0][1]):
        if len(arms) >= 3:
            print(p, " ".join(f"{k}={r}" for k,(r,n) in sorted(arms.items())))
    print("km", round(sum(length(p) for p in routes.values())*.384))
