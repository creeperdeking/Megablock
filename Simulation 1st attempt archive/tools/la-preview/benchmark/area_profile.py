"""Summarise the GP-182 observer CSVs and verify paired replay fingerprints.
Run from the repository root with Python, NumPy and pandas. No city is written.
"""
import argparse
import json
from pathlib import Path
import re

import numpy as np
import pandas as pd

OUT = Path(__file__).resolve().parents[1] / "out"
KINDS = ("workOut", "workBack", "shopOut", "shopBack")


def log(case):
    data = (OUT / f"gp182-{case}.log").read_bytes()
    return data.decode("utf-16" if data.startswith(b"\xff\xfe") else "utf-8-sig")


def load(case, name):
    return pd.read_csv(OUT / f"gp182-{case}-{name}.csv",
                       **({"float_precision": "round_trip"} if int(pd.__version__.split(".")[0]) < 3 else {}))


def bins(case, check):
    lines = log(case)
    def digests(text):
        return re.findall(r"^GP-182 pass (\d+) ([0-9A-F]{64})", text, re.M)

    expected = digests(lines)
    assert expected and [int(i) for i, _ in expected] == list(range(len(expected)))
    if check:
        control = log(case + "-control")
        assert expected == digests(control)
        if case == "la":
            assert all("replay matched all 367470" in t for t in (lines, control))
        else:
            assert re.search(r"Outcome SHA256 \w+", lines)[0] == re.search(r"Outcome SHA256 \w+", control)[0]
    rows = [list(map(int, row.split()[2:])) for row in lines.splitlines() if row.startswith("GP-182 bin ")]
    result = pd.DataFrame(rows, columns="iteration bin sweeps reverse visits shortages late small".split())
    assert result.iteration.nunique() == len(expected) and not result.duplicated(["iteration","bin"]).any()
    return result


def tile_ids(m, side):
    # Assign IDs by square coordinates, using the same floor convention as TransferAreas.
    xy = np.vstack((m[["x","y"]].values, m[["u","v"]].values))
    side = np.broadcast_to(side, len(xy))
    keys = np.column_stack((side, xy // side[:,None])).astype(np.int64)
    return np.unique(keys, axis=0, return_inverse=True)[1].reshape(2, len(m))


def refined(m, flags):
    # Split a parent only while an unprotected flag remains inside it.
    xy = np.vstack((m[["x","y"]].values, m[["u","v"]].values))
    sides = np.full(len(xy), 4096)
    for width in (4096,2048,1024):
        keys = (xy // width).astype(np.int64)
        ids = keys[:,0] * (1 << 32) + keys[:,1]
        a,b = ids.reshape(2,-1)
        split = a[(a == b) & flags & (m.keep.values == 0)]
        sides[np.isin(ids,split)] = width // 2
    return tile_ids(m, sides)


def tally(mask, frame):
    return {col:int(frame[col].values[mask].sum())
            for col in ("visits","revisits","late","checks","shortages","small","requeues","path")} | {
                "links":int(mask.sum()),"active":int((mask & (frame.visits.values>0)).sum())}


def partition(m, r, a, ends, flags=None, individual=False):
    """Count work inside leaves without claiming any of it can be skipped."""
    u,v = ends
    explicit = (u!=v) | m.keep.values.astype(bool)
    if flags is not None:
        explicit |= flags if individual else np.isin(u, u[~explicit & flags])
    inside = ~explicit
    src = a.start.values
    dst = a.end.values
    road = (src>=0)&(dst>=0)
    internal = road & inside[src] & inside[dst]
    # A movement can touch a border at either end. Count it once.
    assert (v[src[internal]] == u[dst[internal]]).all()
    return {
        "tiles":int(np.unique(ends).size),"explicit":int(explicit.sum()),
        "activeExplicit":int((explicit & (r.visits.values>0)).sum()),
        "interior":tally(inside,r),
        "internalMovements":int(internal.sum()),
        "internalCuts":int(a.cuts.values[internal].sum()),
        "internalBlocking":int(a.blocked.values[internal].sum()),
        "externalCuts":int(a.cuts.values[road & explicit[src] & explicit[dst]].sum()),
        "mixedCuts":int(a.cuts.values[road & (explicit[src]!=explicit[dst])].sum()),
        "interiorBound":int((inside & ((r.signal>0)|(r.capacity>0)|(r.blocked>1e-6))).sum())
    }


def joins(m,r,a,access):
    # The strict directed test treats each opposite direction as a legal branch.
    # A second, less restrictive test considers only opening movement support.
    n=len(m)
    incoming=np.bincount(m.end, minlength=1+int(max(m.end.max(),m.start.max())))
    outgoing=np.bincount(m.start, minlength=len(incoming))
    single=(incoming==1)&(outgoing==1)&~np.isin(np.arange(len(incoming)),access)
    downstream=np.zeros(len(incoming),dtype=int)
    downstream[m.start.values]=m.link.values
    dst=downstream[m.end.values]
    sole=single[m.end.values] & (m.start.values!=m.end.values[dst])
    capacity=m.capacity.values
    highway=m.kind.values=="Highway"
    links=sole & highway & highway[dst] & (capacity==capacity[dst])
    result={"highway":tally(links,r),"boulevard":tally(sole & ~m.keep.values.astype(bool) &
            ~m.keep.values[dst].astype(bool) & (capacity==capacity[dst]),r)}
    # Distinct predecessors/successors across classes, including starts and ends.
    edges=a[["start","end"]].drop_duplicates()
    i,j=edges.start.values,edges.end.values
    on=(i>=0)&(j>=0)
    prev=np.bincount(j[j>=0],minlength=n)
    nxt=np.bincount(i[i>=0],minlength=n)
    simple=on&(prev[j]==1)&(nxt[i]==1)&(capacity[i]==capacity[j])&~np.isin(m.end.values[i],access)
    tiles=tile_ids(m,1024)
    avoid=(m.keep.values>0)|(tiles[0]!=tiles[1])
    local=simple & ~avoid[i] & ~avoid[j]
    signaled=np.bincount(a.start.values[a.gate.values>=0],minlength=n)>0
    busy=(r.signal.values>0)|(r.capacity.values>0)|(r.queue.values>1e-6)|(r.blocked.values>1e-6)
    candidates=local & ~signaled[i] & ~busy[i] & ~busy[j]
    for name,mask in [("singleUsed",local),("screened",candidates)]:
        result[name]=tally(np.isin(m.link.values,i[mask]),r)
    if candidates.any():
        ids=np.flatnonzero(candidates)
        pick=ids[r.revisits.values[i[ids]].argmax()]
        result["firstPair"]=[int(i[pick]),int(j[pick])]
    return result


def components(n,src,dst):
    """Strong components of the directed dependency graph, with isolated nodes."""
    edges=[[] for _ in range(n)]
    reverse=[[] for _ in range(n)]
    for i,j in zip(src.tolist(),dst.tolist()):
        edges[i].append(j)
        reverse[j].append(i)
    finished=[]
    seen=bytearray(n)
    for i in range(n):
        if seen[i]:
            continue
        stack=[i]
        while stack:
            k=stack.pop()
            if k<0:
                finished.append(~k)
            elif not seen[k]:
                seen[k]=1
                stack.append(~k)
                stack.extend(edges[k])
    group=np.full(n,-1,dtype=np.int32)
    for seed in reversed(finished):
        if group[seed]!=-1:
            continue
        stack=[seed]
        while stack:
            k=stack.pop()
            if group[k]==-1:
                group[k]=seed
                stack.extend(reverse[k])
    return group


def dependencies(m,a):
    # This union over intervals can include connections used at different
    # times. It characterises possible dependencies, not actual traffic loops.
    out={}
    owners=tile_ids(m,1024)[0]
    for k,name in enumerate(KINDS):
        through=a[(a.kind==k)&(a.start>=0)&(a.end>=0)&(a.cuts>0)]
        i,j=through.start.values,through.end.values
        group=components(len(m),i,j)
        sizes=np.bincount(group,minlength=len(m))
        root=sizes.argmax()
        loop=(group[i]==group[j]) & (sizes[group[i]]>1)
        out[name]={"edges":len(i),"loopCuts":int(through.cuts.values[loop].sum()),
                   "largest":int(sizes[root]),"largestCells":int(np.unique(owners[group==root]).size),
                   "largestCuts":int(through.cuts.values[loop & (group[i]==root)].sum())}
    return out



def opening(m,r,a,access):
    links=len(m)
    everything=np.ones(links,dtype=bool)
    result={"all":tally(everything,r),"byKind":{},"flags":{},"partitions":{},"byClass":{}}
    for k in m.kind.unique():
        result["byKind"][k]=tally(m.kind.values==k,r)
    active=r.visits.values>0
    flags={"delay60":r.workDelay>=60,"delay30":r.workDelay>=30,
           "blocked":r.blocked>1e-6,"queued":r.queue>1e-6,
           "roadLimit":r.capacity>0,"signalLimit":r.signal>0}
    flags["limited"]=flags["blocked"]|flags["roadLimit"]|flags["signalLimit"]
    for k,mask in flags.items():
        result["flags"][k]=tally(mask.values,r)
    result["top"]={i:int(r.revisits.nlargest(i).sum()) for i in
                   sorted({1,round(links*.01),round(links*.05),round(links*.1),round(links*.25)})}
    result["revisited"]=int((r.revisits>0).sum())
    result["heavy"]=r.nlargest(10,"revisits").link.tolist()
    for k in (2,4,8,16):
        result["partitions"][f"fixed{k}"]=partition(m,r,a,tile_ids(m,k*256))
    result["partitions"]["selected"]=partition(m,r,a,tile_ids(m,np.r_[m.side.values,m.other.values]))
    for k in (4,8):
        result["partitions"][f"individual{k}"]=partition(m,r,a,tile_ids(m,k*256),flags["limited"].values,True)
    for k in ("delay60","delay30","blocked","limited"):
        mask=flags[k].values
        result["partitions"][k]=partition(m,r,a,refined(m,mask),mask)
        if k=="limited":
            result["partitions"]["individual"]=partition(m,r,a,refined(m,mask),mask,True)
    result["movements"]=len(a)
    for k,f in enumerate(KINDS):
        x=a[a.kind==k]
        road=x[(x.start>=0)&(x.end>=0)]
        result["byClass"][f]={"cuts":int(x.cuts.sum()),"small":int(x.small.sum()),"blocks":int(x.blocked.sum()),
                             "throughCuts":int(road.cuts.sum()),"throughBlocks":int(road.blocked.sum())}
    share=(r.workOut+r.workBack>0)&(r.shopOut+r.shopBack>0)
    result["mixed"]=tally(share.values,r)
    result["onlyLocal"]=int(((a.start<0)|(a.end<0)).sum())
    result["grants"]=int(a.cuts.sum())
    result["roadCuts"]=int(a.cuts[(a.start>=0)&(a.end>=0)].sum())
    result["roadBlocks"]=int(a.blocked[(a.start>=0)&(a.end>=0)].sum())
    result["propagation"]=dependencies(m,a)
    if access is not None:
        result["joins"]=joins(m,r,a,access)
    result["zeroDelayActive"]=int(((r.workDelay==0)&active).sum())
    if links==122490:
        assert result["partitions"]["selected"]["explicit"]==29778
        assert result["partitions"]["delay60"]["explicit"]==20114
    return result


def change(old, new, n):
    # Compare complete per-class incident movement vectors. Missing arcs
    # become zero. Index external starts and ends independently.
    def amounts(frame):
        key=(((frame.start.values+1)*(n+1)+frame.end.values+1)*4+frame.kind.values)
        assert not pd.Index(key).has_duplicates
        return pd.Series(frame.daily.values,index=key)
    merged=pd.concat([amounts(old),amounts(new)],axis=1).fillna(0)
    key=merged.index.to_numpy()//4
    first=key//(n+1)
    last=key%(n+1)
    def totals(w):
        return (np.bincount(first,w,minlength=n+1)+np.bincount(last,w,minlength=n+1))[1:]
    diff=totals(np.abs(merged[0].values-merged[1].values))
    scale=np.maximum(totals(merged[0].values),totals(merged[1].values))
    active=scale>0
    return active, diff, scale


def series(case,check=True):
    timeline=bins(case,check)
    m=load(case,"map")
    assert np.array_equal(m.link.values,np.arange(len(m)))
    side,other=tile_ids(m,1024)
    interior4=(side==other)&(m.keep.values==0)
    history=[]
    previous=None
    for i,intervals in timeline.groupby("iteration"):
        r=load(case,f"{i}-roads")
        a=load(case,f"{i}-arcs")
        assert np.array_equal(r.link.values,m.link.values)
        for column in ["visits","late","small","shortages"]:
            assert r[column].sum()==intervals[column].sum()
        r["revisits"]=r.visits-(r.visits>0)*len(intervals)
        limited=((r.capacity>0)|(r.signal>0)|(r.blocked>1e-6)).values
        if i==0:
            original=limited.copy()
            split=refined(m,original)
            interior=(split[0]==split[1])&(m.keep.values==0)
            collapsed=interior & ~np.isin(split[0],split[0,interior & original])
            ever=limited.copy()
        ever |= limited
        assert r.revisits.min()>=0 and a["small"].sum()<=a.cuts.sum()
        row={"pass":int(i),"bins":len(intervals),"active":int((r.visits>0).sum()),
             "visits":int(r.visits.sum()),"revisits":int(r.revisits.sum()),"late":int(r.late.sum()),
             "shortages":int(r.shortages.sum()),"small":int(r.small.sum()),
             "cuts":int(a.cuts.sum()),"blocks":int((r.blocked>1e-6).sum()),
             "limited":int(limited.sum()),"newLimited":int((limited & ~original).sum()),
             "insideNew":int((limited & collapsed).sum()),"everInside":int((ever & collapsed).sum()),
             "changed4":int((limited & interior4 & ~original).sum()),
             "everChanged4":int((ever & interior4 & ~original).sum()),
             "from2200":int(intervals.loc[intervals.bin>=132,"visits"].sum()),
             "maxSweeps":int(intervals.sweeps.max()),"sweepLimit":int((intervals.sweeps==384).sum()),
             "mixed":int(((r.workOut+r.workBack>0)&(r.shopOut+r.shopBack>0)).sum())}
        if i==0:
            baseline=opening(m,r,a,load(case,"access").node.values if case=="la" else None)
        else:
            active,diff,scale=change(previous,a,len(m))
            exact=active & (diff==0)
            similar=active & (diff<=0.01*scale)
            owners=np.unique(side[active])
            row.update(incident=int(active.sum()),exact=int(exact.sum()),similar=int(similar.sum()),
                       exactRevisits=int(r.revisits.values[exact].sum()),similarRevisits=int(r.revisits.values[similar].sum()),
                       owners=len(owners),unchangedOwners=int(len(owners)-len(np.unique(side[diff>0]))),
                       movementDelta=float(diff.sum()/scale.sum()))
        previous=a
        history.append(row)
    if len(history)>1:
        baseline["final"]=opening(m,r,a,None)
    baseline["history"]=history
    baseline["checked"]=check
    return baseline


def publish_map():
    """Embed the checked LA opening summary in the offline map."""
    target=Path(__file__).resolve().parents[3]/"docs/simulation/transport-optimization/08a-la-workload.html"
    events=bins("la",True)
    m=load("la","map")
    r=load("la","0-roads")
    data=pd.DataFrame(dict(x=m.x//1024,y=m.y//1024,extra=r.visits-len(events)*(r.visits>0),
                           late=r.late,delay=r.workDelay>=60,blocked=r.blocked>1e-6,
                           limits=(r.signal>0)|(r.capacity>0),roads=np.ones(len(m))))
    grouped=data.groupby(["x","y"],sort=True).sum().reset_index().astype(int)
    day=events.set_index("bin").visits.reindex(range(144),fill_value=0)
    assert grouped.extra.sum()+len(events)*(r.visits>0).sum()==day.sum()
    content=json.dumps(dict(cells=grouped.values.tolist(),day=day.tolist()),separators=(",",":"))
    html=target.read_text(encoding="utf-8")
    before,rest=html.split('<script id="data" type="application/json">')
    after=rest.split('</script>',1)[1]
    target.write_text(before+'<script id="data" type="application/json">'+content+'</script>'+after,
                      encoding="utf-8",newline="\n")


def publish(reports):
    """Bundle aggregate evidence. Do not copy raw player data or checkpoints."""
    assert set(reports)=={"la","dense","suburban"} and all(r["checked"] for r in reports.values())
    result={"city":reports}
    result["paths"]={}
    for width in [4,8]:
        text=log(f"paths{width}")
        assert "verified work link loads" in text and "verified shopping link loads" in text
        entries={}
        for line in text.splitlines():
            if line.startswith("GP-182 paths "):
                tokens=line.split()
                fields=dict(zip(tokens[3::2],tokens[4::2],strict=True))
                row={k:int(v) if v.isdigit() else float(v) for k,v in fields.items()}
                assert row["sequences"]==row["repeated"]+row["singleton"]
                assert row["ports"]<=row["sequences"]<=row["within"]<=row["records"]-row["mixed"]-row["local"]
                assert row["sharedLinks"]<=row["middleLinks"]<=row["allLinks"]
                entries[tokens[2]]=row
        assert len(entries)==4
        result["paths"][width]=entries
    result["bands"]=[]
    for name in ("la-tail","la-tail2"):
        text=log(name)
        digest=re.search(r"^GP-182 pass 0 (\w{64})",text,re.M)[1]
        assert digest in log("la-control") and "replay matched all 367470" in text
        samples=re.findall(r"^GP-182 band 0 (\d+) (\S+) (\S+)",text,re.M)
        assert [int(i) for i,_,_ in samples]==list(range(5))
        result["bands"].append([dict(seconds=float(t),netReduction=float(v)) for _,t,v in samples])
    assert [b["netReduction"] for b in result["bands"][0]]==[b["netReduction"] for b in result["bands"][1]]
    result["intervals"]=bins("la",True).to_dict(orient="records")
    target=Path(__file__).resolve().parents[3]/"docs/simulation/transport-optimization/08a-results.json"
    target.write_text(json.dumps(result,indent=2,allow_nan=False)+"\n",encoding="utf-8",newline="\n")
    publish_map()


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cases",nargs="*",default=["suburban","dense","la"])
    parser.add_argument("--partial",action="store_true",help="skip control while the replay is running")
    parser.add_argument("--publish",action="store_true",help="refresh the checked results and LA map in docs")
    args=parser.parse_args()
    reports={}
    for case in args.cases:
        report=series(case,not args.partial)
        reports[case]=report
        dest=OUT/f"gp182-{case}-summary.json"
        dest.write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
        print(case,len(report["history"]),"passes",report["all"],dest)
    if args.publish:
        publish(reports)


if __name__=="__main__":
    main()
