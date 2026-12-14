"""Build a Release benchmark using disposable, instrumented model sources."""
import hashlib
from pathlib import Path
import subprocess
import sys

here = Path(__file__).resolve().parent
root = here.parents[2]
out = here.parent / "out" / "benchmark"
out.mkdir(parents=True, exist_ok=True)
model = root / "src" / "Model"

def instrument(name, replacements):
    code = (model / name).read_text(encoding="utf-8-sig")
    for needle, extra in replacements:
        if code.count(needle) != 1:
            raise RuntimeError(f"Check instrumentation in {name} at {needle}")
        code = code.replace(needle, extra)
    (out / name).write_text(code, encoding="utf-8")

instrument("TrafficDemand.cs", [
    ("                if (sum <= 0d)\n                    continue;\n                if (direct)",
     """                if (iteration==0 && offers!=null && Probe.AuditTier)
                    Probe.AuditRow(origin,remainingJobs,allowed,cost,tau,weights);
                if (sum <= 0d)
                    continue;
                if (direct)"""),
    ("proposals.Start();", 'var probeStart=System.Diagnostics.Stopwatch.GetTimestamp();\n            proposals.Start();'),
    ("Proposals(iteration,proposalCount);", """Probe.OfferTime+=System.Diagnostics.Stopwatch.GetElapsedTime(probeStart).TotalSeconds;
            Proposals(iteration,proposalCount);
            probeStart=System.Diagnostics.Stopwatch.GetTimestamp();"""),
    ("        var recovered = repair", """        var exchangeStart=System.Diagnostics.Stopwatch.GetTimestamp();
        var recovered = repair"""),
    ("        if (granted!=null)", """        Probe.ExchangeTime+=System.Diagnostics.Stopwatch.GetElapsedTime(exchangeStart).TotalSeconds;
        var finishStart=System.Diagnostics.Stopwatch.GetTimestamp();
        if (granted!=null)"""),
    ("        return new Allocation(assigned, unmatched, residual, remainingJobs, byOrigin, recovered);",
     """        Probe.FinishTime+=System.Diagnostics.Stopwatch.GetElapsedTime(finishStart).TotalSeconds;
        return new Allocation(assigned, unmatched, residual, remainingJobs, byOrigin, recovered);"""),
    ("if (accepted <= Tolerance)", """Probe.AcceptTime+=System.Diagnostics.Stopwatch.GetElapsedTime(probeStart).TotalSeconds;
            if (accepted <= Tolerance)""")
])
instrument("FractionalHiring.cs", [
    ("bool retryRoads=Clearing", 'Probe.Mark("first job allocation");\n        bool retryRoads=Clearing'),
    ("if (retryRoads) Review(fill);", 'if (Clearing) Probe.Mark("first road check");\n        if (retryRoads) Review(fill);'),
    ("if (Clearing && Corridors!.Refill(retry,site,token,bids)) Review(retry);", """Probe.Mark("retry job allocation");
            bool retryCut=Clearing && Corridors!.Refill(retry,site,token,bids);
            if (Clearing) Probe.Mark("retry road check");
            if (retryCut) Review(retry);""")
])
instrument("CorridorBudget.cs", [
    ("var offers=_back.Offers(bids,token);", 'Probe.Mark("merge and work costs");\n        var offers=_back.Offers(bids,token);\n        Probe.Mark("corridor offers");'),
    ("Array.Fill(_out.Grant,1);", 'Probe.Mark("corridor proposed loads");\n        Array.Fill(_out.Grant,1);'),
    ("double Accept(int h,int j,double w)", 'Probe.Mark("corridor limits");\n        double Accept(int h,int j,double w)'),
    ("offers=_back.Offers(bids,token,Accept);", 'offers=_back.Offers(bids,token,Accept);\n        Probe.Mark("corridor accepted offers");'),
    ("Array.Copy(_out.Load,_usedOut,_service.Length);", 'Probe.Mark("corridor accepted loads");\n        Array.Copy(_out.Load,_usedOut,_service.Length);'),
    ("bool constrained=false;", 'Probe.Mark("refill requests");\n        bool constrained=false;'),
    ("if (!constrained)", 'Probe.Mark("refill limits");\n        if (!constrained)'),
    ("private void Commit(CancellationToken token)\n    {",
     'private void Commit(CancellationToken token)\n    {\n        Probe.Mark("refill grants and reload");'),
    ("Refresh(token);", 'Probe.Mark("refill bids and loads");\n        Refresh(token);')
])
instrument("TrafficGraph.cs", [
    ("var accesses = new List<(int Parcel, double X, double Y)>();",
     'Probe.Mark("perimeter segments");\n        var accesses = new List<(int Parcel, double X, double Y)>();'),
    ("if (highways is { SurfaceRoads.Length: >0 })",
     'Probe.Mark("split access and exit points");\n        if (highways is { SurfaceRoads.Length: >0 })'),
    ("ConnectSurfaceRoads(segments,highways);",
     'ConnectSurfaceRoads(segments,highways);\n        Probe.Mark("connect surface roads");'),
    ("highways?.Append(nodes,links,At);",
     'highways?.Append(nodes,links,At);\n        Probe.Mark("build nodes and links");'),
    ("return Finish(nodes, links, gates);",
     'Probe.Mark("build parcel gates");\n        return Finish(nodes, links, gates);')
])
instrument("EmploymentFeedback.cs", [
    ("return Solve(graph, parcels,", 'Probe.Mark("build graph");\n        return Solve(graph, parcels,'),
    ("homeward = TravelTable.Create(n);", 'Probe.BeforeMatrices(graph,parcels,settings,token);\n            homeward = TravelTable.Create(n);'),
    ("routes = new AccessRoutes(graph,", 'Probe.Mark("travel matrices");\n            routes = new AccessRoutes(graph,'),
    ('Checkpoint("departures and parking");', 'Checkpoint("departures and parking");\n        Probe.AuditFreeTable(homeward,"screening",token);'),
    ('Checkpoint("free assignment");', 'Checkpoint("free assignment");\n        Probe.AuditFreeTable(homeward,"free assignment",token);'),
    ('Checkpoint("network setup");', 'Checkpoint("network setup");\n        Probe.AuditFreeTable(homeward,"network setup",token);'),
    ("if (stocks!=null) opening=free.OpenMarket(start.Out,start.Back,stocks,token);",
     """Probe.CheckOpening(free,start.Out,start.Back,warm,token);
            if (stocks!=null) opening=free.OpenMarket(start.Out,start.Back,stocks,token);"""),
    ("var outcomes=monitor.Observe(current,network!,pressure,ages!,exits,token);",
     'var outcomes=monitor.Observe(current,network!,pressure,ages!,exits,token);\n                Probe.Mark("economic monitor");')
])
instrument("AccessRoutes.cs", [
    ("var distance=workspace.Search.To(g.Gates[destination]);",
     "long routeTick=System.Diagnostics.Stopwatch.GetTimestamp(); var distance=workspace.Search.To(g.Gates[destination]); Probe.RouteTime(ref routeTick,0);"),
    ("Array.Sort(workspace.Keys,order);",
     "Array.Sort(workspace.Keys,order); Probe.RouteTime(ref routeTick,1);"),
    ("var best=workspace.Best;",
     "Probe.RouteTime(ref routeTick,2); var best=workspace.Best;"),
    ("_packed.Save(destination,order,reachable);",
     "Probe.RouteTime(ref routeTick,3); _packed.Save(destination,order,reachable); Probe.RouteTime(ref routeTick,4);"),
    ("_direct![destination]=direct.Finish(order.AsSpan(0,reachable));",
     "_direct![destination]=direct.Finish(order.AsSpan(0,reachable)); Probe.RouteTime(ref routeTick,5);"),
    ("Compile(d,outward,homeward,workspace);", """if (d%512==0) Probe.Progress(d,PackedBytes);
                Compile(d,outward,homeward,workspace);
                if (d+1==_policies.Length) Probe.Progress(d+1,PackedBytes);""")
])
files = [p for folder in (model,root/"src"/"Io") for p in folder.rglob("*.cs")]
digest = hashlib.sha256()
for p in sorted(files):
    digest.update(p.read_bytes())
print("Model and Io SHA256",digest.hexdigest(),flush=True)
subprocess.run(["dotnet","build",str(here/"Benchmark.csproj"),"-c","Release","--nologo","-v","q","-p:UseSharedCompilation=false"],cwd=root,check=True)
sys.exit(subprocess.call(["dotnet",str(here/"bin"/"Release"/"net8.0"/"Benchmark.dll"),*sys.argv[1:]],cwd=root))
