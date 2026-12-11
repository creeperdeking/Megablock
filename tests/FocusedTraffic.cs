using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public partial class FocusedTraffic
{
    const string City = "9F3AC3E2A49F36AEAC69B9ECBDA0C5D05BB3A2769A8B41510EEA9E605EEE0F4F";
    const int Steps = 8640;
    static readonly string Root = Path.Combine(TrafficStudy.ProjectRoot, ".godot", "focused-7d");
    static readonly int[] Sites = [1771, 636];
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    static PhysicalRunInput Compile(bool mixed, int cells = 4, double h = 5)
    {
        var data = Path.Combine(TrafficStudy.ProjectRoot, "data");
        Assert.Equal(City, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(data,"city.json")))));
        var s = ProjectStore.Load(data).Session;
        var d = TrafficDemand.Compile(s.City, s.Library);
        var input = PhysicalRunInput.Compile(d, s.City.Traffic, new PhysicalOptions {
            LinkOnly = mixed, Resolution = new CtmResolution { CellTargetMeters = 384d/cells,
                MaxStepSeconds = h, MatchLinkTriangle = !mixed } });
        Assert.Null(input.Failure);
        return input;
    }

    sealed class Site(PhysicalRunInput input, int focal)
    {
        readonly BoulevardGraph graph = input.Demand.Graph;
        public int Node => graph.Links[focal].From;
        public HashSet<int> Roads => graph.Incoming[Node].Concat(graph.Outgoing[Node]).ToHashSet();
        public int[] Exits => Roads.SelectMany(i => graph.Outgoing[graph.Links[i].To]).Except(Roads).Order().ToArray();
    }
    record Frame(double[] Supply, double[] Stock, double[] Held, PhysicalStepRequest[] Requests);
    [Theory]
    [InlineData("Matched")]
    [InlineData("L5")]
    public void CaptureFocused(string model)
    {
        if (Environment.GetEnvironmentVariable("CAPTURE7D") != model) return;
        Directory.CreateDirectory(Root);
        var input = Compile(model == "L5");
        var sites = Sites.Select(i => new Site(input,i)).ToArray();
        var roads = sites.SelectMany(s => s.Roads).Distinct().Order().ToArray();
        var exits = sites.SelectMany(s => s.Exits).Distinct().Order().ToArray();
        var scope = roads.Concat(exits).ToHashSet();
        var queues = Enumerable.Range(0,input.Queues.Length).Where(q => roads.Contains(input.Queues[q].Link)).ToArray();
        IOutboundRun run = input.LinkOnly ? new MulticommodityLtmRun(input,new LtmOptions {
            Bins=72, DiagnosticTrace=true, DiagnosticLinks=scope }) :
            AggregateRun.Start(input,72,recordDetail:true,traceLinks:scope);
        var m = run as MulticommodityLtmRun;
        var c = run as AggregateRun;
        using var file = File.Create(Path.Combine(Root,model+".gz"));
        using var writer = new StreamWriter(new GZipStream(file,CompressionLevel.Fastest));
        writer.WriteLine(JsonSerializer.Serialize(new { City, roads, exits, queues, model, h=5, Steps,
            sites=sites.Select(s=>new {s.Node,s.Roads,s.Exits}),
            routing=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
                input.Commodities,input.Transitions },Json))) }));
        var requests = new List<PhysicalStepRequest>();
        void Keep(PhysicalStepRequest r) {
            if (scope.Contains(r.ToLink) || roads.Contains(r.FromLink)) requests.Add(r);
        }
        while(run.Advance())
        {
            requests.Clear();
            if(m != null) m.TraceRequests(Keep); else c!.TraceRequests(Keep);
            var frame = new Frame(exits.Select(i=>m != null ? m.Boundaries.Receiving[i] :
                c!.TraceCellBudget(input.LinkFirst[i]).Receiving).ToArray(),
                roads.Select(i=>m != null ? m.Boundaries.A[i]-m.Boundaries.B[i] :
                    Enumerable.Range(input.LinkFirst[i],input.LinkCells[i]).Sum(j=>c!.Cell(j))).ToArray(),
                queues.Select(q=>m != null ? m.Queues[q] : c!.TraceQueue(q)).ToArray(), requests.ToArray());
            writer.WriteLine(JsonSerializer.Serialize(frame));
        }
        var r=run.Finish();
        Assert.False(r.Failed,r.Failure);
        var path=Path.Combine(TrafficStudy.ProjectRoot,".godot","study-7d-investigation-ed77af7","replays",model+"-clean-1");
        using var clean=new GZipStream(File.OpenRead(path+".gz"),CompressionMode.Decompress);
        var series=JsonSerializer.Deserialize<TrafficStudy.Series>(clean)!;
        Assert.Equal(series.In,r.Admitted);
        Assert.Equal(series.Out,r.Discharge);
        Assert.Equal(series.End,r.EndStock);
        Assert.Equal(series.Queue,r.EndQueueByLink);
        Assert.Equal(series.Time,r.RoadTime);
        Assert.Equal(series.Arrivals,r.BinArrivals);
        Assert.Equal(series.Storage,r.Storage);
        Assert.Equal(series.Demand,input.Demand.Volumes.Select(v=>v.WorkOut+v.ShopOut).ToArray());
        Assert.Equal(JsonDocument.Parse(File.ReadAllText(path+".json")).RootElement.GetProperty("Residual").GetDouble(),r.Residual);
    }
}
