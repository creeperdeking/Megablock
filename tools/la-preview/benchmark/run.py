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
    ("proposals.Clear();", 'var probeStart=System.Diagnostics.Stopwatch.GetTimestamp();\n            proposals.Clear();'),
    ("Proposals(iteration,proposals.Count);", """Probe.OfferTime+=System.Diagnostics.Stopwatch.GetElapsedTime(probeStart).TotalSeconds;
            Proposals(iteration,proposals.Count);
            probeStart=System.Diagnostics.Stopwatch.GetTimestamp();"""),
    ("if (accepted <= Tolerance)", """Probe.AcceptTime+=System.Diagnostics.Stopwatch.GetElapsedTime(probeStart).TotalSeconds;
            if (accepted <= Tolerance)""")
])
instrument("FractionalHiring.cs", [
    ("bool retryRoads=Clearing", 'Probe.Mark("first job allocation");\n        bool retryRoads=Clearing'),
    ("if (Clearing && Corridors!.Refill(retry", 'Probe.Mark("retry job allocation");\n            if (Clearing && Corridors!.Refill(retry')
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
    ("outward = new double[n][];", """Probe.BeforeMatrices(graph,parcels,settings,token);
            outward = new double[n][];"""),
    ("routes = new AccessRoutes(graph,", 'Probe.Mark("travel matrices");\n            routes = new AccessRoutes(graph,'),
    ("var outcomes=monitor.Observe(current,network!,pressure,ages!,exits,token);",
     'var outcomes=monitor.Observe(current,network!,pressure,ages!,exits,token);\n                Probe.Mark("economic monitor");')
])
instrument("AccessRoutes.cs", [
    ("for (int d = 0; d < _policies.Length; d++)", """Probe.Mark("junctions");
        if (Probe.Sampling)
        {
            // Independent memory diagnostic only. Never return incomplete routes to Solve.
            int count=Math.Min(_policies.Length,256);
            long bytes=0;
            for (int i=0;i<count;i++)
            {
                int destination=(int)((i+0.5)*_policies.Length/count);
                var p=Compile(destination,null,null);
                bytes+=4L*(p.Order.Length+p.Offset.Length+p.Edge.Length)+8L*p.Share.Length;
            }
            Probe.SampleDone(count,bytes,_policies.Length);
            throw new Probe.InsufficientMemory();
        }
        for (int d = 0; d < _policies.Length; d++)"""),
    ("var search = g.Route(destination, towardOrigin: true);", """var search = g.Route(destination, towardOrigin: true);
        if (Probe.Sampling)
        {
            Probe.Mark("sample route search");
            double sum=0;
            for (int h=0;h<g.Gates.Length;h++) sum+=g.TimeTo(search,h);
            GC.KeepAlive(sum);
            Probe.Mark("sample times without matrix writes");
        }"""),
    ("return new Policy(order, offset, edge, share);", """if (Probe.Sampling) Probe.Mark("sample policy compilation");
        return new Policy(order, offset, edge, share);""")
])
files = [p for folder in (model,root/"src"/"Io") for p in folder.rglob("*.cs")]
digest = hashlib.sha256()
for p in sorted(files):
    digest.update(p.read_bytes())
print("Model and Io SHA256",digest.hexdigest(),flush=True)
subprocess.run(["dotnet","build",str(here/"Benchmark.csproj"),"-c","Release","--nologo","-v","q","-p:UseSharedCompilation=false"],cwd=root,check=True)
sys.exit(subprocess.call(["dotnet",str(here/"bin"/"Release"/"net8.0"/"Benchmark.dll"),*sys.argv[1:]],cwd=root))
