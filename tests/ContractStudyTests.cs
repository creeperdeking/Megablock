using Xunit;
using Xunit.Abstractions;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class ContractStudyTests(ITestOutputHelper output)
{
    private static T Study<T>(int target,Func<T> solve,bool complete=false)
    {
        var previous=EmploymentCandidates.Override;
        try
        {
            EmploymentCandidates.Override=(target,complete);
            return solve();
        }
        finally
        {
            EmploymentCandidates.Override=previous;
        }
    }

    private static TrafficDemand.Allocation Allocate(int target,double[] workers,double[] jobs,bool complete=false)
    {
        var am=TravelTable.Create(jobs.Length,false);
        am[0][1]=5401;
        var index=Study(target,()=>new EmploymentCandidates(am,am.Transpose(),null,default),complete);
        index.BeginTier(0,jobs.Select((w,k)=>(k,false,w)).ToList(),workers,(_,_)=>true,default);
        return TrafficDemand.AllocateCapacity(workers,jobs,index.Allows,
            (_,_)=>0,1200,default,true,bids:new PayBids(workers.Length,jobs.Length,
                (h,k)=>k%2==0 ? workers[h]*.25 : workers[h]),candidates:index);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SampledPayrollPreservesMargins(bool complete)
    {
        const int n=128;
        var workers=Enumerable.Repeat(4d,n).ToArray();
        var jobs=Enumerable.Repeat(5d,n).ToArray();
        jobs[3]=200;
        var baseline=Allocate(0,workers,jobs);
        var a=Allocate(16,workers,jobs,complete);
        var repeat=Allocate(16,workers,jobs,complete);
        Assert.True(a.ByOrigin.Sum(r=>r.Length)<baseline.ByOrigin.Sum(r=>r.Length)/2);
        var used=new double[n];
        for (int h=0;h<n;h++)
        {
            var row=a.ByOrigin[h];
            Assert.Equal(row,repeat.ByOrigin[h]);
            Assert.Contains(row,p=>p.Destination==3);
            Assert.InRange(row.Where(p=>p.Destination%2==0).Sum(p=>p.Workers),0,1.0000001);
            Assert.Equal(a.Assigned[h],row.Sum(p=>p.Workers),7);
            Assert.Equal(workers[h],a.Assigned[h]+a.Unmatched[h]+a.Residual[h],7);
            foreach (var (k,w) in row)
            {
                Assert.True(w>0);
                used[k]+=w;
            }
        }
        Assert.DoesNotContain(a.ByOrigin[0],p=>p.Destination==1);
        for (int k=0;k<n;k++)
        {
            Assert.InRange(used[k],0,jobs[k]+1e-7);
            Assert.Equal(jobs[k],used[k]+a.Vacant[k],7);
        }
    }

    [Fact]
    public void UnsampledVacanciesRemainUnresolved()
    {
        var workers=new double[128];
        workers[0]=50;
        var jobs=Enumerable.Repeat(1d,workers.Length).ToArray();
        var a=Allocate(8,workers,jobs);
        Assert.True(a.Residual[0]>0 && a.Vacant.Sum()>0);
        Assert.Equal(0,a.Unmatched[0]);
        Assert.Equal(workers[0],a.Assigned[0]+a.Residual[0],7);
        var recovered=Allocate(8,workers,jobs,true);
        Assert.Equal(workers[0],recovered.Assigned[0],7);
        Assert.Equal(0,recovered.Residual[0],7);
        Assert.Equal(78,recovered.Vacant.Sum(),7);
        Assert.DoesNotContain(recovered.ByOrigin[0],p=>p.Destination==1);
        Assert.InRange(recovered.ByOrigin[0].Where(p=>p.Destination%2==0).Sum(p=>p.Workers),0,12.5000001);
    }

    // Same street grid and exit intervention with jobs distributed over
    // more sites so that the live target actually samples the connected arm.
    private static EditorSession WideDistrict(Layout layout)
    {
        var s=Start(22,10);
        for (int y=0;y<10;y++)
        for (int x=0;x<20;x++)
            Place(s,x<10 ? x : x+2,y,5000,x>=10 ? 3500 : 0,500,2000);
        Bridge(s,9,13,5,layout==Layout.Connected);
        s.City.Reconcile(s.Library);
        return s;
    }

    private double West(Layout layout,int? target=null,bool complete=true,bool wide=false)
    {
        var s=wide ? WideDistrict(layout) : DecisionStudy.District(layout);
        var profile=new SimulationProfile();
        EmploymentFeedback Solve()=>profile.Measure(()=>new TurnSnapshot(s.City,s.Library).Calculate(evolve:true));
        var turn=target is int t ? Study(t,Solve,complete) : Solve();
        var a=turn.Plan;
        Assert.True(turn.Fractional && a.ShoppingFeedback && turn.NetworkMode==NetworkMode.Spillback);
        double hires=0,crossing=0;
        for (int h=0;h<a.Parcels.Length;h++)
        {
            if (a.Parcels[h].X>=10*Side) continue;
            hires+=a.Limited.Assigned[h];
            foreach (var (j,w) in a.Limited.Workplaces[h])
                if (a.Parcels[j].X>=10*Side) crossing+=w;
        }
        long skipped=profile.Counts.GetValueOrDefault("sampled out work offers");
        output.WriteLine($"{Hash(s)} {layout} wide {wide} target {target??SimulationParameters.Labour.ContractTarget}, skipped {skipped}, west {hires:R}, crossing {crossing:R}, total {a.Limited.Assigned.Sum():R}, unresolved {a.Limited.Residual.Sum():R}, below {turn.Review!.Below90:R}, unmet {turn.Review.UnmetShopping:R}, settled {turn.Settled}, rounds {turn.Rounds.Length}");
        if (layout==Layout.Divided) Assert.Equal(0,crossing);
        else
        {
            Assert.True(crossing>0);
            if (wide || target>0) Assert.True(skipped>0);
        }
        return hires;
    }

    [TrafficBenchmark]
    public void LiveBridge()
    {
        Assert.True(West(Layout.Connected)>West(Layout.Divided));
        Assert.True(West(Layout.Connected,wide:true)>West(Layout.Divided,wide:true));
    }

    [TrafficBenchmark]
    public void BridgeResponse()
    {
        double Gain(int target,bool complete)=>West(Layout.Connected,target,complete)-West(Layout.Divided,target,complete);
        double exact=Gain(0,false);
        Assert.True(exact>0);
        foreach (bool complete in new[]{false,true})
        {
            output.WriteLine($"Completion {complete}");
            double sampled=Gain(12,complete);
            output.WriteLine($"Western gain {exact:R} vs {sampled:R}, relative change {sampled/exact-1:P2}");
            Assert.InRange(sampled/exact,.9,1.1);
        }
    }
}
