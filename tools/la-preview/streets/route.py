"""Build a sparse set of surface-road links between the LA opening's detached frontages."""
from collections import Counter, defaultdict
from pathlib import Path
import csv
import hashlib
import heapq
import json
import math
import struct
import sys

HERE = Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent/"highways"))
from geo import ROOT, pt, ll
sys.path.insert(0,str(ROOT/".godot/la-inputs/lib"))
import numpy as np
from PIL import Image

OUT = HERE.parent/"out/streets"
SOURCE = ROOT/"tools/age-pyramid/data/metro/highways-raw.json"
STEP = 384
DIRECTIONS = [(1,0),(1,1),(0,1),(-1,1),(-1,0),(-1,-1),(0,-1),(1,-1)]
HEIGHTS = struct.unpack("<263169h",(ROOT/"data/terrain/elevation-half.bin").read_bytes())


def height(p):
    return HEIGHTS[p[1]*513+p[0]]


def components(city):
    parent = {}
    def root(p):
        while parent.setdefault(p,p)!=p:
            parent[p]=parent[parent[p]]
            p=parent[p]
        return p

    def join(a,b):
        x,y=root(a),root(b)
        parent[max(x,y)]=min(x,y)

    blocks = {}
    centers = set()
    for block in city["placements"]:
        x,y = block["x"]//128,block["y"]//128
        blocks[x,y] = block["stock"]
        centers.add((x+1,y+1))
        for i in range(3):
            for j in range(3):
                if i!=1 or j!=1:
                    join((x,y),(x+i,y+j))
    # The exit stage established mutual reachability of all installed ramps.
    for site in city["infrastructure"]["exits"]:
        point=site["x"]//128,site["y"]//128
        assert point in parent
        join((-1,-1),point)
    groups=defaultdict(list)
    for p,s in blocks.items():
        groups[root(p)].append(s)
    groups=dict(groups)
    edges=defaultdict(list)
    for p in parent:
        if p!=(-1,-1) and height(p)>0:
            edges[root(p)].append(p)
    assert len(groups)==111 and len(groups[-1,-1])==12214
    return groups,edges,centers


def road_hints():
    # Project sampled street centrelines to the grid. Prefer the closest
    # local alignment. Turn pockets never add through lanes.
    raw=SOURCE.read_bytes()
    if hashlib.sha256(raw).hexdigest()!="f6d9192df8afe5c25a269f29c5e56902513563f153c4fa963ccfc9fb81771ab3":
        raise ValueError("Unexpected road snapshot")
    hints={}
    for way in json.loads(raw)["elements"]:
        t=way["tags"]
        if t["highway"] not in ("primary","trunk") or t.get("access") in ("no","private"):
            continue
        lanes=t.get("lanes","")
        width=int(lanes) if lanes.isdigit() else 1
        if t.get("oneway")!="yes":
            width//=2
        width=max(1,min(3,width))
        name=t.get("name",t.get("ref","unnamed"))
        points=[pt(**p) for p in way["geometry"]]
        for (x,y),(u,v) in zip(points,points[1:]):
            length=math.hypot(u-x,v-y)
            if length==0:
                continue
            count=max(1,math.ceil(length*5))
            for i in range(count):
                f=(i+.5)/count
                a,b=x+f*(u-x),y+f*(v-y)
                for col in (math.floor(a),math.floor(a)+1):
                    for row in (math.floor(b),math.floor(b)+1):
                        d=math.hypot(a-col,b-row)
                        if d>.93:
                            continue
                        old=hints.get((col,row))
                        if old is None or d<old[0]:
                            hints[col,row]=(d,(u-x)/length,(v-y)/length,width,name,way["id"])
    return hints


def evidence(p,q,hints):
    dx,dy=q[0]-p[0],q[1]-p[1]
    length=math.hypot(dx,dy)
    score=0
    best=(0,1,"",0)
    for node in (p,q):
        if node in hints:
            d,x,y,width,name,way=hints[node]
            alignment=abs(dx*x+dy*y)/length
            value=min(1,(1-d)*1.6)*alignment**2
            score+=value*.5
            best=max(best,(value,width,name,way))
    return score,best[1:]


def water_grid():
    # Sample the original SCAG land-use tiles at 1/10 half-block intervals.
    # This also catches inland lakes above sea level.
    cache=ROOT/".godot/la-inputs"
    info=json.loads((cache/"scaglayer.json").read_bytes())["drawingInfo"]["renderer"]["uniqueValueInfos"]
    color=next(e["symbol"]["color"][:3] for e in info if e["value"]=="Water")
    water=np.zeros((5121,5121),dtype=bool)
    for path in sorted(cache.glob("land_*_*.png")):
        i,j=map(int,path.stem.split("_")[1:])
        west,south=-118.4+i*.6,33.9+j*.6
        corners=[pt(y,x) for x in (west,west+.6) for y in (south,south+.6)]
        start,end=[(max(0,int(min(v)*10)),min(5121,int(max(v)*10)+1)) for v in zip(*corners)]
        y,x=np.ogrid[end[0]:end[1],start[0]:start[1]]
        lat,lon=ll(x/10,y/10)
        u=np.floor((lon-west)*3000).astype(int)
        v=1799-np.floor((lat-south)*3000).astype(int)
        inside=(u>=0)&(v>=0)&(u<1800)&(v<1800)
        with Image.open(path) as im:
            pixels=np.asarray(im.convert("RGB"))
            section=water[end[0]:end[1],start[0]:start[1]]
            section[inside]=np.all(pixels[v[inside],u[inside]]==color,axis=1)
    return water


def route(groups,edges,centers,hints,water):
    # Grow a tree from the served network. On reaching a new group, all
    # its frontages and the new road become zero-cost sources. This lets
    # neighbouring towns share an approach without building duplicate links.
    owners={p:k for k,points in edges.items() for p in points}
    distances,previous={},{}
    queue=[]
    served=set()
    def seed(p):
        distances[p]=0
        previous[p]=None
        heapq.heappush(queue,(0,p))

    def connect(k):
        served.add(k)
        for p in edges[k]:
            seed(p)

    connect((-1,-1))
    paths=[]
    while queue:
        cost,p=heapq.heappop(queue)
        if cost!=distances[p]:
            continue
        if p in owners and owners[p] not in served:
            path=[p]
            while previous[path[-1]] is not None:
                path.append(previous[path[-1]])
            paths.append((owners[p],path))
            connect(owners[p])
            for point in path[1:-1]:
                seed(point)
            continue
        x,y=p
        h=height(p)
        for dx,dy in DIRECTIONS:
            q=x+dx,y+dy
            if not (0<=q[0]<=512 and 0<=q[1]<=512) or q in centers or height(q)<=0:
                continue
            if distances.get(q,math.inf)<=cost:
                continue
            if dx and dy and height((x+dx,y))+height((x,y+dy))+h+height(q)<=0:
                continue
            step=math.hypot(dx,dy)
            grade=abs(h-height(q))/(STEP*step)
            if grade>.12:
                continue
            score,_=evidence(p,q,hints)
            weight=step*(1+2.6*(1-score)+2*(grade/.10)**2)
            if previous[p] is not None:
                vx,vy=x-previous[p][0],y-previous[p][1]
                weight+=2*(1-(vx*dx+vy*dy)/(step*math.hypot(vx,vy)))
            new=cost+weight
            if new>=distances.get(q,math.inf):
                continue
            wet=sum(1 for k in range(1,10) if water[10*y+k*dy,10*x+k*dx])
            if wet>=3:
                continue
            new+=wet*4
            if new<distances.get(q,math.inf):
                previous[q]=p
                distances[q]=new
                heapq.heappush(queue,(new,q))
    missing=set(groups)-served
    if missing!={(32,372)}:
        raise ValueError(f"Check detached groups: {missing}")
    return paths


def export(paths,groups,hints):
    OUT.mkdir(exist_ok=True,parents=True)
    links=[]
    stats=[]
    for group,path in paths:
        cells=groups[group]
        km=0
        grade=0
        names=Counter()
        aligned=0
        widths=[]
        for a,b in zip(path,path[1:]):
            dist=math.dist(a,b)*STEP
            km+=dist/1000
            grade=max(grade,abs(height(a)-height(b))/dist)
            score,(width,name,way)=evidence(a,b,hints)
            if score>=.5:
                names[name]+=1
                aligned+=dist/1000
                widths.append(width)
            else:
                widths.append(1)
        # Use a conservative uniform width along each connection.
        lanes=sorted(widths)[(len(widths)-1)//2]
        stats.append([*group,len(cells),round(sum(s["residents"] for s in cells)),
                      round(sum(sum(s["activeJobs"].values()) for s in cells)),
                      *[round(v,5) for v in ll(group[0]+1,group[1]+1)],
                      round(km,3),round(grade*100,1),lanes,round(aligned,3),
                      " / ".join(name for name,_ in names.most_common(4))])
        start=path[0]
        for i in range(1,len(path)):
            a,b=path[i-1:i+1]
            if i==len(path)-1 or (b[0]-a[0],b[1]-a[1])!=(path[i+1][0]-b[0],path[i+1][1]-b[1]):
                links.append([*start,*b,lanes])
                start=b
    with (OUT/"roads.csv").open("w",newline="",encoding="utf8") as file:
        csv.writer(file,lineterminator="\n").writerows([["x0","y0","x1","y1","lanes"],*links])
    with (OUT/"groups.csv").open("w",newline="",encoding="utf8") as file:
        csv.writer(file).writerows([["groupX","groupY","blocks","residents","jobs","lat","lon","km","maxGradePercent","lanes","alignedKm","nearbyRoads"],*stats])
    print("New groups, blocks, km, aligned km, max grade, strokes, lanes",len(paths),sum(t[2] for t in stats),
          round(sum(t[7] for t in stats),2),round(sum(t[10] for t in stats),2),max(t[8] for t in stats),len(links),Counter(t[9] for t in stats))
    for row in sorted(stats,key=lambda r:-r[7])[:14]:
        print(row)


if __name__=="__main__":
    if not __debug__:
        raise ValueError("Run with checks enabled")
    city=json.loads((ROOT/(sys.argv[1] if len(sys.argv)>1 else "data/city.json")).read_bytes())
    groups,edges,centers=components(city)
    hints=road_hints()
    export(route(groups,edges,centers,hints,water_grid()),groups,hints)
