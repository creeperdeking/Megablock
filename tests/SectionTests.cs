using Xunit;

namespace Megablock.Tests;

public sealed class SectionTests
{
    // Two paths in a single leaf. Retain the unused branch 1->3 in the
    // routing graph even when its movement is absent for this assignment.
    private static SpillbackStudy Run(bool reduced,double work=6,double shop=0,
        bool access=false,bool cross=false,double branch=0,double local=0,bool signal=false,
        double length=1000,double capacity=60)
    {
        var graph=BoulevardGraph.FromDirected([(0,2),(4,2),(cross?1024:8,2),(4,4)],
            [(0,1,length,10,60),(1,2,1000,10,capacity),(0,3,1000,10,60),
             (3,2,1000,10,60),(1,3,1000,10,60)],
            access ? [(0,0),(1,2),(0,1)] : [(0,0),(1,2)],2,0,10);
        var routes=new AccessRoutes(graph,default);
        var settings=new TrafficSettings { ShoppingReturnDelayHours=0 };
        foreach (var curve in new[]{settings.ToWork,settings.Shopping,settings.FromWork})
        {
            Array.Clear(curve);
            curve[^2]=1;
            curve[^1]=9;
        }
        static EdgeVolume Mix(double x,double y=0)=>new() { WorkOut=x,ShopOut=y };
        var desired=Enumerable.Range(0,routes.Gates).Select(_=>Mix(0)).ToArray();
        desired[0]=Mix(work+branch,shop);
        desired[1]=Mix(work+local,shop);
        desired[2]=Mix(3);
        desired[3]=Mix(3+branch);
        desired[4]=Mix(branch);
        int from=signal ? routes.Through(0) : 0;
        var arcs=new List<AccessRoutes.Arc>{new(from,1,Mix(work,shop)),new(2,3,Mix(3))};
        if (branch>0)
        {
            arcs.Add(new(0,4,Mix(branch)));
            arcs.Add(new(4,3,Mix(branch)));
        }
        var demand=new AccessRoutes.Demand(desired,arcs.OrderBy(a=>a.From).ToArray(),
            Enumerable.Range(0,routes.Gates+1).Select(i=>arcs.Count(a=>a.From<i)).ToArray(),0);
        SpillbackStudy.EarlySwitch=128;
        SpillbackStudy.LocalReset=true;
        SpillbackStudy.UseSections=reduced;
        try
        {
            var study=SpillbackStudy.Run(routes,demand,settings,true,default,
                Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray(),null);
            Assert.InRange(study.MaxStorageExcess,0,1e-7);
            Assert.InRange(study.MaxServiceExcess,0,1e-7);
            Assert.All(study.Journeys,j=>Assert.InRange(Math.Abs(j.Balance),0,1e-5));
            return study;
        }
        finally
        {
            SpillbackStudy.EarlySwitch=null;
            SpillbackStudy.LocalReset=SpillbackStudy.UseSections=false;
        }
    }

    [Fact]
    public void ThroughRoad()
    {
        var baseline=Run(false,shop:2);
        var reduced=Run(true,shop:2);
        Assert.Equal(2,reduced.Pairs);
        Assert.True(reduced.Projected>=4);
        Assert.Equal(baseline.Grants(),reduced.Grants());
        Assert.Equal(baseline.Delays,reduced.Delays);
        Assert.Equal(9,reduced.Journeys[0].Finished,9);
        Assert.Equal(2,reduced.Journeys[2].Finished,9);
    }

    [Fact]
    public void Branches()
    {
        Assert.Equal(1,Run(true,access:true).Pairs);
        Assert.Equal(0,Run(true,cross:true).Pairs);
        Assert.Equal(1,Run(true,capacity:90).Pairs);
        Assert.Equal(1,Run(true,local:1).Pairs);
        Assert.Equal(1,Run(true,signal:true).Pairs);
        var shared=Run(true,branch:1);
        Assert.Equal(0,shared.Pairs);
        Assert.Equal(Run(false,branch:1).Grants(),shared.Grants());
    }

    [Fact]
    public void UpstreamShortage()
    {
        // The narrow entry grants only ten. The next two open roads
        // can both pass twenty, and must restore exactly ten on the join.
        var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(3,0),(1,1)],
            [(0,1,1000,10,60),(1,2,1000,10,120),(2,3,1000,10,120),
             (0,4,1000,10,120),(4,3,1000,10,120)],[(0,0),(1,3)],2,0,10);
        var routes=new AccessRoutes(graph,default);
        var settings=new TrafficSettings();
        Array.Clear(settings.ToWork);
        Array.Clear(settings.FromWork);
        Array.Clear(settings.Shopping);
        settings.ToWork[^1]=1;
        var v=new EdgeVolume { WorkOut=12 };
        var demand=new AccessRoutes.Demand([v,v,v,new(),new()],
            [new(0,1,v),new(1,2,v)],[0,1,2,2,2,2],0);
        SpillbackStudy Study()=>SpillbackStudy.Run(routes,demand,settings,true,default,
            Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray(),null);
        var original=Study();
        SpillbackStudy.UseSections=true;
        try
        {
            var reduced=Study();
            Assert.Equal(1,reduced.Projected);
            Assert.Equal(10,reduced.Journeys[0].Finished,9);
            Assert.Equal(2,reduced.Journeys[0].Queued,9);
            Assert.Equal(original.Grants(),reduced.Grants());
            Assert.Equal(original.Delays,reduced.Delays);
        }
        finally { SpillbackStudy.UseSections=false; }
    }

    [Fact]
    public void LateLimit()
    {
        // A shared 10-unit service binds in the last bin. The 3-unit
        // independent route must remain unaffected even with short storage.
        var baseline=Run(false,work:12,shop:8,length:1);
        var reduced=Run(true,work:12,shop:8,length:1);
        Assert.True(reduced.Projected>=3);
        Assert.True(reduced.Retained>0);
        Assert.True(reduced.Journeys.Sum(j=>j.Held)>0);
        Assert.Equal(15,reduced.Journeys.Sum(j=>j.Finished),8);
        Assert.Equal(baseline.Grants(),reduced.Grants());
        Assert.Equal(baseline.Delays,reduced.Delays);
    }
}
