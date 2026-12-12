using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

// GP-041. Keep this experiment outside the turn and the physical weekday.
// One group, fixed population, fixed jobs. No smoothing across network edits.
public class AdaptiveStudy
{

    [Fact]
    public void Reversal()
    {
        var s = new TrafficSettings { EmployedResidentPercent = 100 };
        TrafficParcel[] sites = [new(0,0,1,1,100,0,0), new(1,0,1,1,0,60,0),new(2,0,1,1,0,60,0)];
        WorkAccess Option(double a, double b) => new(sites,s,[[0,a,b],[0,0,0],[0,0,0]],
            [[0,60,60],[0,0,0],[0,0,0]],feedback:true);
        var first=Option(60,2000);
        var second=Option(2000,60);
        var state=new EmploymentRetention(3);
        var m=state.Update(first.Limited,second);
        Assert.Equal(0,state.Retained);
        var blended=state.Update(m,first);
        Check(blended,first);
        Assert.True(state.Retained>0);
        Assert.Equal(100,blended.Assigned[0],6);
        var blocked=Option(5400,60);
        var openOnly=state.Update(blended,blocked);
        Check(openOnly,blocked);
        Assert.Equal(0,openOnly.WorkersAt(0,1));
        Assert.Equal(40,openOnly.Unmatched[0],6);
        var refill=state.Update(openOnly,first);
        Check(refill,first);
        Assert.Equal(100,refill.Assigned[0],6);
    }

    [TrafficBenchmark]
    public void Compare() => Cases(false);

    [TrafficBenchmark]
    public void SlowerPrices() => Cases(true);

    private static void Cases(bool slow)
    {
        EmploymentFeedback.Run([new(0,0,256,256,100,100,0)], new());
        Directory.CreateDirectory(TrafficStudy.Folder);
        foreach (bool east in new[]{ slow, !slow })
        {
            var parcels = Enumerable.Range(0,2000).Select(i =>
            {
                int x = i%50, y = i/50;
                bool home = (x+y)%2 == 0;
                return new TrafficParcel(x*256,y*256,256,256,home ? 10000 : 0,
                    home ? 0 : !east ? 5000 : x>=25 ? 10000 : 0, x%10 == 1 && y%10 == 0 ? 20000 : 0);
            }).ToArray();
            Measure(east ? "east" : "distributed",parcels,new(),slow);
        }
    }

    private static void Measure(string name, TrafficParcel[] parcels, TrafficSettings settings, bool slow)
    {
        int updates = slow ? EmploymentRetention.Limit : 10;
        var path = Path.Combine(TrafficStudy.Folder,$"{(slow ? "slower" : "adaptive")}-{name}-{Guid.NewGuid():N}.jsonl");
        void Record(object data) => File.AppendAllText(path,JsonSerializer.Serialize(data)+Environment.NewLine);
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Parcels = parcels, Traffic = settings })));
        long start = GC.GetAllocatedBytesForCurrentThread();
        var clock = Stopwatch.StartNew();
        int n = parcels.Length;
        var graph = BoulevardGraph.FromParcels(parcels, settings);
        var outward = Enumerable.Range(0,n).Select(_ => new double[n]).ToArray();
        var homeward = Enumerable.Range(0,n).Select(_ => new double[n]).ToArray();
        var routes = new AccessRoutes(graph,default,outward,homeward);
        var free = new WorkAccess(parcels,settings,outward,homeward,default,graph,feedback:true);
        double prep = clock.Elapsed.TotalSeconds;
        long prepBytes = GC.GetAllocatedBytesForCurrentThread()-start;
        Assert.False(free.UsesQualifications);
        Assert.All(Enumerable.Range(0,n).Where(h => free.Workforce[h]>0),h => Assert.True(free.JobsFrom[h].InRange>0));
        Record(new {name,hash,prep,prepBytes,workers=free.Workforce.Sum(),jobs=free.Jobs.Sum()});
        foreach (bool adaptive in slow ? new[]{true} : new[]{false,true})
        {
            double elapsed = prep;
            long bytes = prepBytes;
            clock.Restart();
            start = GC.GetAllocatedBytesForCurrentThread();
            var state = adaptive ? new EmploymentRetention(n) : null;
            var costs = free;
            var matches = free.Limited;
            GateDelay[]? prior = null;
            // Each next evaluation is an independent check of the preceding
            // installed assignment. The last proposal is discarded.
            for (int k = 0; k <= updates; k++)
            {
                var pressure = CongestionEstimate.Price(free,routes,matches,default);
                Assert.True(pressure.MaxServiceExcess<=1e-7);
                double weight = prior == null ? 1 : !slow || k==updates ? .5 : EmploymentRetention.Weight(k);
                var delays = pressure.Resources.Select((r,i) => prior == null ? r.Delay :
                    r.Delay*weight+prior[i]*(1-weight)).ToArray();
                var table = routes.Costs(free,delays,default);
                var response = new WorkAccess(parcels,settings,table.Out,table.Back,default,graph,pressure,feedback:true);
                double placed = matches.Assigned.Sum(), rawOut = 0, rawBack = 0, below = 0, over = 0, shift = 0;
                double expectedBelow = 0, flips = 0;
                for (int h = 0; h<n; h++)
                foreach (var (j,w) in matches.Workplaces[h])
                {
                    var a = costs.Cost(h,j);
                    var b = response.Cost(h,j);
                    // Invert the expectation update to price the installed assignment
                    // against its own raw traffic without another graph sweep.
                    double am = a.Out+(b.Out-a.Out)/weight;
                    double pm = a.Back+(b.Back-a.Back)/weight;
                    if (!(am+1e-6>=outward[h][j] && pm+1e-6>=homeward[h][j]))
                        Assert.Fail("Cost below legal minimum.");
                    rawOut += w*am;
                    rawBack += w*pm;
                    if (am+pm<Commute.Budget) below+=w;
                    if (am+pm>Commute.Budget) over+=w;
                    if (a.Total<Commute.Budget) expectedBelow+=w;
                    if (b.Total>Commute.Budget) flips+=w;
                    shift+=w*(Math.Abs(b.Out-a.Out)+Math.Abs(b.Back-a.Back));
                }
                double gap = Difference(matches,response.Limited,free.Workforce.Sum());
                var next = state != null && k<updates ? state.Update(matches,response) : response.Limited;
                double? change = k==updates ? null : Difference(matches,next,free.Workforce.Sum());
                Check(next,response);
                if (!adaptive && k==2)
                    Assert.Equal(name=="east" ? .33239302338017535 : .16394478628682577, gap, 7);
                double seconds = clock.Elapsed.TotalSeconds;
                elapsed += seconds;
                bytes += GC.GetAllocatedBytesForCurrentThread()-start;
                var mean = (rawOut+rawBack)/placed;
                Record(new {adaptive,weight,completed=k,elapsed,seconds,bytes,peak=Process.GetCurrentProcess().PeakWorkingSet64,
                    placed,unmatched=matches.Unmatched.Sum(),unresolved=matches.Residual.Sum(),vacant=matches.Vacant.Sum(),
                    rawOut=rawOut/placed,rawBack=rawBack/placed,mean,belowFilled=below/placed,belowAll=below/free.Jobs.Sum(),
                    over,expectedBelow=expectedBelow/placed,expectedMean=(matches.OutSeconds.Sum()+matches.BackSeconds.Sum())/placed,
                    gap,change,shift=shift/placed,flips,retained=k==updates ? null : state?.Retained,
                    refill=k==updates ? null : state?.Refill,pressure.Deferred,pressure.Outstanding,pressure.ResidualOffers,
                    pressure.SpillbackRisks,pressure.Periods,pressure.UnmetShopping,pressure.Hotspot});
                clock.Restart();
                start = GC.GetAllocatedBytesForCurrentThread();
                prior=delays;
                costs=response;
                matches=next;
            }
        }
    }

    private static double Difference(Employment old, Employment next, double workers)
    {
        var row = new double[old.Assigned.Length];
        double common = 0;
        for (int h=0;h<row.Length;h++)
        {
            common+=Math.Min(old.Unmatched[h]+old.Residual[h],next.Unmatched[h]+next.Residual[h]);
            foreach (var (j,w) in old.Workplaces[h]) row[j]=w;
            foreach (var (j,w) in next.Workplaces[h]) common+=Math.Min(w,row[j]);
            foreach (var (j,_) in old.Workplaces[h]) row[j]=0;
        }
        return Math.Max(0,1-common/workers);
    }

    private static void Check(Employment a, WorkAccess plan)
    {
        var used = new double[plan.Jobs.Length];
        for (int h=0; h<used.Length;h++)
        {
            double assigned=0;
            foreach (var (j,w) in a.Workplaces[h])
            {
                if (!(w>0 && plan.Cost(h,j).Eligibility==WorkEligibility.Feasible)) Assert.Fail("Invalid retained match.");
                used[j]+=w;
                assigned+=w;
            }
            Assert.True(a.Unmatched[h]>=0 && a.Residual[h]>=0 && a.Vacant[h]>=0);
            Assert.InRange(Math.Abs(assigned-a.Assigned[h]),0,1e-7);
            Assert.InRange(Math.Abs(assigned+a.Unmatched[h]+a.Residual[h]-plan.Workforce[h]),0,
                Math.Max(1e-7,1e-10*plan.Workforce[h]));
        }
        for (int j=0;j<used.Length;j++) Assert.InRange(Math.Abs(used[j]+a.Vacant[j]-plan.Jobs[j]),0,
            Math.Max(1e-7,1e-10*plan.Jobs[j]));
    }

}
