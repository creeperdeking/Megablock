"""Match local ramp groups to actual LA block borders on the same freeway."""
import csv
import gzip
import json
import math
import sys
from collections import Counter, defaultdict
from statistics import median
from design import load, draw, check, plus
from geo import HERE, OUT, ROOT

STEP = 384
MIN_SPACING = 800
MAX_SNAP = 2000
GROUP = 500


def geometry(city):
    paths, network = draw(load())
    check(paths, network)
    # A crossing is eligible only where an existing block supplies a
    # transverse street. Walk each side in half-block increments.
    borders = defaultdict(set)
    for p in city["placements"]:
        x, y = p["x"]//128, p["y"]//128
        for offset in range(3):
            for edge in (0, 2):
                borders[x+edge,y+offset].add(0)
                borders[x+offset,y+edge].add(1)
    sites = defaultdict(dict)
    distances = {}
    for route, path in paths.items():
        along = [0]
        for a,b in zip(path,path[1:]):
            along.append(along[-1]+STEP*math.dist(a,b))
        distances[route] = along
        for i,p in enumerate(path):
            if len(network[p])>2:
                # A bent route at a freeway junction cannot use a single
                # axis. Never bridge two different freeways via a local exit.
                if i==0 or i==len(path)-1 or any(a+c!=2*b for a,b,c in zip(path[i-1],p,path[i+1])):
                    continue
            for j in (i+1,i-1):
                if not 0<=j<len(path):
                    continue
                delta = tuple((b-a)*(j-i) for a,b in zip(p,path[j]))
                if any(delta[k] for k in borders.get(p,())):
                    sign = 1 if delta>(0,0) else -1
                    sites[route][i] = (delta[0]*sign,delta[1]*sign,sign)
                    break
    return paths,network,sites,distances


def match(rows, paths, distances):
    matched = defaultdict(list)
    unmatched = []
    for row in rows:
        number, throat, heading, street = row[:4]
        candidates = [r for r in paths if r.rstrip("bwN")==str(number)]
        if not candidates:
            unmatched.append((row,"no corridor"))
            continue
        def nearest(r, xy):
            return min((math.dist(p,xy),i) for i,p in enumerate(paths[r]))
        error, route, i = min((d,r,i) for r in candidates for d,i in [nearest(r,throat)])
        path = paths[route]
        if error*STEP>1500:
            unmatched.append((row,"outside modelled section"))
            continue
        a,b = path[max(0,i-2)],path[min(i+2,len(path)-1)]
        forward = sum((y-x)*z for x,y,z in zip(a,b,heading))>0
        # Project the street end continuously on the route so opposite
        # carriageways are grouped before rounding to the half-block grid.
        def project(k):
            p,q = path[k:k+2]
            dx,dy = q[0]-p[0],q[1]-p[1]
            t = ((street[0]-p[0])*dx+(street[1]-p[1])*dy)/(dx*dx+dy*dy)
            t = min(1,max(0,t))
            return math.dist(street,(p[0]+t*dx,p[1]+t*dy)), distances[route][k]+t*STEP*math.hypot(dx,dy)
        _,along = min(project(k) for k in range(max(0,i-12), min(i+12,len(path)-1)))
        matched[route].append((along,forward,row))
    return matched,unmatched


def assign(paths,network,sites,distances,matched,unmatched):
    groups = []
    for route, records in matched.items():
        group = []
        for record in sorted(records):
            if group and record[0]-group[0][0]>GROUP:
                groups.append((route,group))
                group = []
            group.append(record)
        groups.append((route,group))

    def center(group):
        return tuple(sum(r[2][3][k] for r in group)/len(group) for k in range(2))

    def options(route,group):
        xy = center(group)
        along = median(g[0] for g in group)
        return sorted((STEP*math.dist(xy,paths[route][i]),i) for i in sites[route]
                      if abs(distances[route][i]-along)<=MAX_SNAP*1.25)

    def priority(item):
        route,group = item
        size = len({(f,r[4]) for _,f,r in group})
        return -size, min(options(route,group),default=(math.inf,0))[0], route,group[0][0]

    # Every junction in the frozen LA layout is connected for spacing.
    # With a 384 m step only two axial steps can fit under 800 m.
    def vicinity(point):
        yield point
        for arm in network[point]:
            p = plus(point,arm)
            yield p
            for other in network[p]:
                q = plus(p,other)
                if STEP*(math.dist(point,p)+math.dist(p,q))<MIN_SPACING:
                    yield q

    def choices(route,group):
        return [(route,i) for d,i in options(route,group) if d<=MAX_SNAP]

    placed = {}
    def conflicts(key):
        route,i = key
        return {placed[p] for p in vicinity(paths[route][i]) if p in placed and placed[p]!=key}

    clusters = defaultdict(list)
    def install(key,group):
        clusters[key].append(group)
        placed[paths[key[0]][key[1]]] = key

    pending = []
    for route,group in sorted(groups,key=priority):
        for key in choices(route,group):
            if not conflicts(key):
                install(key,group)
                break
        else:
            pending.append((route,group))

    # A previous choice can occupy the only viable crossing for a second
    # ramp group. Allow one local move if all earlier groups still fit.
    for route,group in pending:
        available = choices(route,group)
        for key in available:
            blockers = conflicts(key)
            if len(blockers)!=1:
                continue
            old, = blockers
            r,j = old
            others = clusters[old]
            alternatives = choices(r,[record for g in others for record in g])
            for new in alternatives:
                if new==old or conflicts(new)-{old} or paths[r][new[1]] in vicinity(paths[route][key[1]]):
                    continue
                if any(new not in choices(r,g) for g in others):
                    continue
                del placed[paths[r][j]],clusters[old]
                for g in others:
                    install(new,g)
                install(key,group)
                break
            else:
                continue
            break
        else:
            unmatched.extend((r,"spacing" if available else "no nearby border") for _,_,r in group)
    return {k:[item for g in groups for item in g] for k,groups in clusters.items()}


def shared_limits(installed):
    # A common feeder or collector can carry several freeway movements.
    # Split its lanes among the movements rather than crediting every one
    # with all its lanes. The smallest legal service setting is 900/h.
    loads = defaultdict(set)
    for site,group in installed.items():
        for _,forward,row in group:
            for way in row[6]:
                loads[way].add((site,forward,row[4]))
    limits = {}
    for group in installed.values():
        for _,_,row in group:
            share = min(w/len(loads[k]) for k,w in zip(row[6],row[8]))
            limits[row[6][0]] = min(row[5],2 if share>=2 else 1 if share>=1 else .5)
    return limits


def rate(group, sign, terminal, limits):
    # The strongest distinct throat per direction, never sum parallel
    # branches or the turning lanes at a street junction.
    rates = defaultdict(int)
    for _,forward,row in group:
        key = (forward == (sign>0), row[4])
        rates[key] = max(rates[key],int(limits[row[6][0]]*1800))
    if len(rates)==4 and not terminal:
        return [rates[f,e] for f in (True,False) for e in (1,0)]
    # Shared pairs are the editor's smallest representation of partial
    # access. Round down, including 2700 -> 1800. Missing side gets minimum.
    def shared(e):
        total = rates[True,e]+rates[False,e]
        return 3600 if total>=3600 else 1800 if total>=1800 else 900
    return [shared(1),shared(0),0,0]


def build(source):
    city = json.loads(source.read_bytes())
    if city["year"]!=2019 or len(city["placements"])!=12726 or not __debug__:
        raise ValueError("Expected the populated LA opening with assertions enabled")
    paths, network, sites, distances = geometry(city)
    rows = json.loads(gzip.decompress((HERE/"ramps.json.gz").read_bytes()))
    matched,unmatched = match(rows,paths,distances)
    installed = assign(paths,network,sites,distances,matched,unmatched)
    OUT.mkdir(exist_ok=True,parents=True)
    offsets, rates = [], []
    limits = shared_limits(installed)
    with (OUT/"exits.csv").open("w",newline="") as file:
        writer = csv.writer(file)
        writer.writerow("route x y dx dy entry exit reverseEntry reverseExit traces meanStreetOffsetM ways".split())
        for (route,i),group in sorted(installed.items()):
            xy = paths[route][i]
            dx,dy,sign = sites[route][i]
            capacities = rate(group,sign,len(network[xy])==1,limits)
            rates.extend(capacities)
            errors = [STEP*math.dist(r[3],xy) for _,_,r in group]
            offsets.extend(errors)
            writer.writerow([route,xy[0]*128,xy[1]*128,dx,dy,*capacities,len(group),
                            round(sum(errors)/len(group)), " ".join(str(r[6][0]) for _,_,r in group)])
    with (OUT/"ramp-audit.csv").open("w",newline="") as file:
        writer = csv.writer(file)
        writer.writerow("route x y direction movement throatWay source streetOffsetM baseRate sharedLimit".split())
        for (route,i),group in sorted(installed.items()):
            xy = paths[route][i]
            sign = sites[route][i][2]
            for _,forward,row in group:
                writer.writerow([route,xy[0]*128,xy[1]*128,
                                "forward" if forward==(sign>0) else "reverse",
                                "entry" if row[4] else "exit",row[6][0],row[7],
                                round(STEP*math.dist(row[3],xy)),int(row[5]*1800),int(limits[row[6][0]]*1800)])
    with (OUT/"unmatched.csv").open("w",newline="") as file:
        writer = csv.writer(file)
        writer.writerow(["route","x","y","entry","way","reason"])
        for r,reason in unmatched:
            writer.writerow([r[0],*r[3],r[4],r[6][0],reason])
    assert len(offsets)+len(unmatched)==len(rows)
    print("sites",len(installed),"split",len(installed)-rates.count(0)//2,"rates",Counter(rates))
    print("matched",len(offsets),"unmatched",Counter(reason for _,reason in unmatched))
    print("street offsets (m) median, p95, max",*[round(sorted(offsets)[int((len(offsets)-1)*f)]) for f in (.5,.95,1)])
    print(Counter(r for r,i in installed))


if __name__=="__main__":
    build(ROOT/(sys.argv[1] if len(sys.argv)>1 else "data/city.json"))
