using Xunit;

namespace Megablock.Tests;

public class NetworkTests
{
    private static TrafficSettings Pulse()
    {
        var s=new TrafficSettings { EmployedResidentPercent=100,WorkplaceAttendancePercent=100,
            WorkCarModePercent=100,WorkOccupantsPerVehicle=1,ShoppingVisitsPercent=0 };
        Array.Clear(s.ToWork);
        Array.Clear(s.FromWork);
        Array.Fill(s.ToWork,1,0,6);
        Array.Fill(s.FromWork,1,72,6);
        return s;
    }

    private static TrafficParcel Site(int people,int jobs) => new(0,0,1,1,people,jobs,0);
    private static EmploymentFeedback Run(BoulevardGraph g,TrafficParcel[] sites,NetworkMode mode,
        TrafficSettings? settings=null,EmploymentFeedback? cache=null,bool fractional=false)
    {
        var stocks=sites.Select(p=>BlockStock.Full(new(0,p.Population,p.Jobs,0,p.Jobs),1980)).ToArray();
        return EmploymentFeedback.Solve(g,sites,settings??Pulse(),cache:cache,cityTurn:true,stocks:stocks,networkMode:mode,fractional:fractional);
    }
    private static BoulevardGraph Crossing(double capacity) => BoulevardGraph.FromDirected(
        [(0,0),(1,0)],[(0,1,100,10,capacity),(1,0,100,10,10000)],
        [(0,0),(1,0),(2,1),(3,1)],4,10,90);
    private static TrafficParcel[] Town() => [Site(1800,0),Site(1800,0),Site(0,1800),Site(0,1800)];

    [Fact]
    public void Bridge()
    {
        var a=Run(Crossing(1800),Town(),NetworkMode.Shared);
        Assert.Equal(1800,a.Review!.Filled,6);
        Assert.Equal(1800,a.Plan.Limited.Unmatched.Sum(),6);
        Assert.Equal(1800,a.Plan.Limited.Vacant.Sum(),6);
        Assert.Equal(900,a.Plan.Limited.Assigned[0],6);
        Assert.Equal(900,a.Plan.Limited.Assigned[1],6);
        Assert.Equal(0,a.Departures.Sum(d=>d.Total));
        Assert.Equal(1,a.ReservedShare![0],6);
        Assert.Equal(3600,Run(Crossing(3600),Town(),NetworkMode.Shared).Review!.Filled,6);
        Assert.True(a.Settled);
    }

    [Fact]
    public void QueuedBridge()
    {
        var g=Crossing(1800);
        var a=Run(g,Town(),NetworkMode.Queued);
        var q=a.Review!.Queue!;
        Assert.Equal(2100,a.Review.Filled,6);
        Assert.Equal(1050,a.Plan.Limited.Assigned[0],6);
        Assert.Equal(1050,a.Plan.Limited.Assigned[1],6);
        Assert.Equal(1500,a.Plan.Limited.Unmatched.Sum(),6);
        Assert.Equal(1500,a.Plan.Limited.Vacant.Sum(),6);
        Assert.Equal(330,a.Review.OutSeconds!.Value,6);
        Assert.Equal(600,q.PeakSeconds,6);
        Assert.Equal(175,q.VehicleHours,6);
        Assert.Equal(300,q.PeakBacklog,6);
        Assert.Equal(1,q.QueuedGates);
        Assert.Equal(0,q.EndBacklog,7);
        Assert.Equal(0,a.Departures.Sum(d=>d.Total));
        Assert.Equal(1,a.ReservedShare![0],6);
        var s=Pulse();
        Array.Fill(s.ToWork,1,0,12);
        var wide=Run(g,Town(),NetworkMode.Queued,s);
        Assert.Equal(3600,wide.Review!.Filled,6);
        Assert.Equal(0,wide.Review.Queue!.PeakSeconds);
        Array.Clear(s.ToWork);
        Array.Fill(s.ToWork,1,TrafficSettings.Steps-6,6);
        var late=Run(g,Town(),NetworkMode.Queued,s);
        Assert.Equal(1800,late.Review!.Filled,6);
        Assert.Equal(0,late.Review.Queue!.EndBacklog,7);
        Assert.Equal(1800,Run(g,Town(),NetworkMode.Shared,cache:a).Review!.Filled,6);
    }

    [Fact]
    public void QueuedWindows()
    {
        // Compare attainable volume in 21 directions with every interval
        // on the uncompressed grid. Include repeated rates and no service.
        var rng=new Random(631);
        for(int t=0;t<12;t++)
        {
            var bins=new SharedService.Period[TrafficSettings.Steps];
            for(int i=0;i<bins.Length;i++)
            {
                if(i>0 && rng.Next(4)==0) { bins[i]=bins[i-1]; continue; }
                var f=new EdgeVolume { WorkOut=rng.Next(6)/100d,WorkBack=rng.Next(5)/100d };
                double cap=rng.Next(t%3==0 ? 0 : 1,10);
                bins[i]=new(f,f.WorkOut,f.WorkBack,[cap],[cap]);
            }
            var limits=new List<WorkLimit>();
            new WorkQueue(bins,1).Compile(0,limits);
            for(int a=0;a<=20;a++)
            {
                int b=20-a;
                double exact=double.PositiveInfinity;
                for(int i=0;i<bins.Length;i++)
                {
                    double sum=0,room=bins[i].Room[0];
                    for(int j=i;j<bins.Length;j++)
                    {
                        sum+=a*bins[j].Profile.WorkOut+b*bins[j].Profile.WorkBack;
                        if(j+1<bins.Length) room+=bins[j+1].Room[0];
                        if(sum>0) exact=Math.Min(exact,room/sum);
                    }
                }
                double projected=limits.Where(c=>a*c.Out+b*c.Back>0).Min(c=>c.Room/(a*c.Out+b*c.Back));
                Assert.Equal(exact,projected,7);
            }
        }
    }

    [Fact]
    public void QueueShopping()
    {
        var routes=new AccessRoutes(Crossing(1800),default);
        var s=Pulse();
        Array.Clear(s.Shopping);
        s.Shopping[6]=1;
        s.ToWork.CopyTo(s.FromWork,0);
        var pool=new SharedService(routes,s,true);
        var volumes=new EdgeVolume[routes.Gates];
        volumes[0].ShopOut=120;
        pool.Begin(volumes);
        var empty=new double[routes.Gates];
        pool.Grants(empty,empty,new double[routes.Gates],new double[routes.Gates],default);
        pool.PrepareSpare();
        Assert.Equal(990,pool.Take([0],[0],1800),6);
        Assert.Equal(0,pool.Take([0],[],1800),6);
        var actual=(EdgeVolume[])volumes.Clone();
        actual[0].WorkOut=actual[0].WorkBack=990;
        Assert.Equal(0,pool.Verify(actual),6);
        actual[0].ShopOut+=30;
        Assert.Equal(30,pool.Verify(actual),6);
        Assert.Equal(600,pool.Queue!.Review!.PeakSeconds,6);
    }

    [Fact]
    public void QueueMetering()
    {
        // The aligned reservation screen sees two tight roads. For the
        // travel estimate, the first limits offers reaching the second.
        var g=BoulevardGraph.FromDirected([(0,0),(1,0),(2,0)],
            [(0,1,100,10,1800),(1,2,100,10,1800),(2,0,100,10,10000)],
            [(0,0),(1,2)],2,10,90);
        var a=Run(g,Pair(),NetworkMode.Queued);
        Assert.Equal(2100,a.Review!.Filled,6);
        Assert.Equal(2,a.Review.Queue!.QueuedGates);
        Assert.Equal(350,a.Review.Queue.VehicleHours,6);
        // 40 s free flow, 300 s at the first road, 1.5 s running
        // delay at capacity on the second road.
        Assert.Equal(341.5,a.Review.OutSeconds!.Value,6);
    }

    [Fact]
    public void QueuedReturn()
    {
        var g=BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,10000),(1,0,100,10,1800)],
            [(0,0),(1,1)],2,10,90);
        var a=Run(g,Pair(),NetworkMode.QueuedBoth);
        Assert.Equal(2100,a.Review!.Filled,6);
        Assert.Equal(330,a.Review.BackSeconds!.Value,6);
        Assert.InRange(a.Review.OutSeconds!.Value,30,31);
        Assert.Equal(0,a.ReservedWait![0]);
        Assert.Equal(600,a.ReservedWait[1],6);
        Assert.Equal(a.Review,Run(g,Pair(),NetworkMode.QueuedBoth,cache:a).Review);
    }

    [Fact]
    public void QueueBudget()
    {
        // With little spare daily time a 300 s mean queue puts the
        // assignment beyond the budget. Repricing must feed back.
        var g=BoulevardGraph.FromDirected([(0,0),(1,0)],
            [(0,1,100,10,1800),(1,0,51800,10,100000)],[(0,0),(1,1)],2,10,90);
        var a=Run(g,Pair(),NetworkMode.Queued);
        Assert.Equal(2100,a.Rounds[0].Placed,6);
        Assert.Equal(0,a.Rounds[1].Placed,6);
        Assert.Equal(0,a.Plan.Limited.AboveBudget.Sum());
        Assert.False(a.Settled);
        Assert.Equal(0,a.Departures[0].Total);
    }

    [Fact]
    public void QueueSignals()
    {
        var (g,incoming,_,_)=TrafficFixtures.SignalArms();
        TrafficParcel[] sites=[Site(3000,0),Site(0,1500),Site(0,1500)];
        var strict=Run(g,sites,NetworkMode.Shared);
        var a=Run(g,sites,NetworkMode.Queued);
        Assert.True(a.Review!.Filled>strict.Review!.Filled);
        Assert.InRange(a.Review.Queue!.PeakSeconds,1,600.000001);
        Assert.InRange(a.Review.Queue.DeadlineExcess,0,1e-7);
        int left=g.Links.Length+2*incoming;
        Assert.True(a.ReservedWait![left]>0 || a.ReservedWait[left+1]>0);
    }

    [Fact]
    public void Overlap()
    {
        var g=BoulevardGraph.FromDirected([(0,0),(1,0)],[(0,1,100,10,1000),(1,0,100,10,1000)],
            [(0,0),(1,1),(2,1),(3,0)],4,10,90);
        var s=Pulse();
        TrafficParcel[] p=[Site(1800,0),Site(1800,0),Site(0,1800),Site(0,1800)];
        // Both directions also have a local option, which should recover
        // denied hires without creating new positions.
        var separated=Run(g,p,NetworkMode.Shared,s);
        s.ToWork.CopyTo(s.FromWork,0);
        var a=Run(g,p,NetworkMode.Shared,s);
        double CrossingHires(Employment m) => m.WorkersAt(0,2)+m.WorkersAt(1,3);
        Assert.True(CrossingHires(separated.Plan.Limited)>1500);
        Assert.Equal(1000,CrossingHires(a.Plan.Limited),6);
        Assert.Equal(1,a.ReservedShare![0],6);
        Assert.Equal(1,a.ReservedShare[1],6);
        Assert.Equal(3600,a.Review!.Filled,6);
        Assert.Equal(3600,a.Review.Filled+a.Plan.Limited.Vacant.Sum(),6);
    }

    [Fact]
    public void SameGateTwice()
    {
        var routes=new AccessRoutes(Crossing(1800),default);
        var s=Pulse();
        s.ToWork.CopyTo(s.FromWork,0);
        var pool=new SharedService(routes,s);
        pool.Begin(new EdgeVolume[routes.Gates]);
        var empty=new double[routes.Gates];
        pool.Grants(empty,empty,new double[routes.Gates],new double[routes.Gates],default);
        pool.PrepareSpare();
        // A shared gate on the two paths must support both directions
        // simultaneously. The second offer cannot reuse the same room.
        Assert.Equal(900,pool.Take([0],[0],1800),6);
        Assert.Equal(0,pool.Take([0],[],1800),6);
        Assert.Equal(1,pool.Peak[0],6);
    }

    [Fact]
    public void Signals()
    {
        var (g,incoming,_,_)=TrafficFixtures.SignalArms();
        var a=Run(g,[Site(3000,0),Site(0,1500),Site(0,1500)],NetworkMode.Shared);
        int left=g.Links.Length+2*incoming;
        Assert.InRange(a.Review!.Filled,1,2999);
        Assert.True(a.ReservedShare![left]>.99 || a.ReservedShare[left+1]>.99);
        Assert.All(a.Rounds,r=>Assert.InRange(r.ReservationExcess,0,1e-7));
    }

    [Fact]
    public void Tiers()
    {
        var sites=Town();
        sites[0]=sites[0] with { Skills=new(.8,0) };
        sites[2]=sites[2] with { Skills=new(0,.5) };
        var a=Run(Crossing(1800),sites,NetworkMode.Both);
        Assert.Equal(1800,a.Review!.Filled,6);
        Assert.Equal(900,a.Plan.Limited.Bands!.RequiredFilled[2],6);
        Assert.Equal(1800,a.Plan.Economy!.Sum(b=>b.OfficeFilled),6);
        Assert.Equal(0,a.Plan.Limited.AboveBudget.Sum());
    }

    private static BoulevardGraph Roads(double bypass,double back=10000,double length=300) =>
        BoulevardGraph.FromDirected([(0,0),(1,0),(0,1)],
            [(0,1,100,10,1800),(1,0,100,10,back),(0,2,length,10,bypass),(2,1,length,10,bypass)],
            [(0,0),(1,1)],2,10,90);
    private static TrafficParcel[] Pair()=>[Site(3600,0),Site(0,3600)];

    private static BoulevardGraph Corridor(double bypass, double returnSeconds = 10) =>
        BoulevardGraph.FromDirected([(0,0),(1,0),(2,0),(0,1)],
            [(0,1,100,10,3600),(1,2,100,10,1800),(2,0,returnSeconds*10,10,10000),
             (0,3,300,10,bypass),(3,2,300,10,bypass)], [(0,0),(1,2)],2,10,90);

    [Fact]
    public void FractionalSpillback()
    {
        Assert.Equal(30, EmploymentFeedback.RoundLimit(true, NetworkMode.Spillback));
        Assert.Equal(5, EmploymentFeedback.RoundLimit(false, NetworkMode.Spillback));
        Assert.Equal(14, EmploymentFeedback.RoundLimit(true, NetworkMode.None));
        var blocked = Run(Corridor(0), Pair(), NetworkMode.Spillback, fractional:true);
        var open = Run(Corridor(3600), Pair(), NetworkMode.Spillback, fractional:true);
        Assert.True(blocked.Review!.Spillback!.BlockedRoads > 0);
        Assert.True(open.Rounds[^1].DetourLegs > 0);
        Assert.True(open.Review!.MeanSeconds < blocked.Review.MeanSeconds);
        Assert.Contains(open.Rounds, r => r.Retained > 0 && r.DetourLegs > 0);
        var constrained = Run(Corridor(0,3900), Pair(), NetworkMode.Spillback, fractional:true);
        Assert.Contains(constrained.Rounds, r => r.QuantityCut > 0 && r.Retained > 0);
        foreach (var turn in new[] { blocked, open, constrained })
        {
            Assert.True(turn.Fractional);
            Assert.False(turn.ShadowPricing);
            Assert.Null(turn.HiringPrices);
            Assert.Null(turn.ReservedShare);
            Assert.NotNull(turn.Review!.Spillback);
            Assert.InRange(turn.Rounds.Length, 1, FractionalHiring.SpillbackLimit);
            if (turn.Rounds.Length < FractionalHiring.SpillbackLimit) Assert.True(turn.Settled);
            var m = turn.Plan.Limited;
            Assert.Equal(3600, m.Assigned.Sum()+m.Unmatched.Sum()+m.Residual.Sum(), 6);
            Assert.Equal(3600, m.Assigned.Sum()+m.Vacant.Sum(), 6);
            Assert.Equal(0, m.AboveBudget.Sum());
        }
        Assert.Equal(open.Review, Run(Corridor(3600), Pair(), NetworkMode.Spillback, cache:open, fractional:true).Review);
        Assert.Throws<InvalidOperationException>(() => Run(Corridor(0),Pair(),NetworkMode.QueuedBoth,fractional:true));
    }

    [Fact]
    public void SpillbackBypass()
    {
        var blocked = Run(Corridor(0),Pair(),NetworkMode.Spillback);
        var c = blocked.Plan.Congestion!;
        Assert.True(c.Resources[1].BlockedEntry);
        Assert.Equal(28,c.Resources[1].MaxBacklog,6);
        Assert.Equal(1,blocked.Review!.Spillback!.BlockedRoads);
        Assert.Equal(0,blocked.Review.Pending,6);
        Assert.Equal(3600,blocked.Review.Filled,6);
        var open = Run(Corridor(3600),Pair(),NetworkMode.Spillback);
        Assert.True(open.Rounds[^1].DetourLegs > 0);
        Assert.True(open.Review!.MeanSeconds < blocked.Review.MeanSeconds);
        Assert.NotNull(open.Review.Spillback);
        Assert.Null(open.ReservedShare);
        Assert.Null(Run(Corridor(3600),Pair(),NetworkMode.Reroute).Review!.Spillback);
    }

    [Fact]
    public void Bypass()
    {
        var g=Roads(3000);
        var fixedPlan=Run(g,Pair(),NetworkMode.Fixed);
        var choice=Run(g,Pair(),NetworkMode.Reroute);
        Assert.True(choice.Review!.MeanSeconds<fixedPlan.Review!.MeanSeconds);
        Assert.True(choice.Rounds[^1].DetourLegs>0);
        var both=Run(g,Pair(),NetworkMode.Both);
        Assert.Equal(3600,both.Review!.Filled,6);
        Assert.Equal(1800,both.Rounds[^1].DetourLegs,6);
        Assert.Equal(1,both.ReservedShare![0],6);
        Assert.Equal(.6,both.ReservedShare[2],6);
        Assert.True(both.Review.OutSeconds>=55);
        Assert.InRange(both.Review.BackSeconds!.Value,30,31);
        Assert.True(both.Plan.Cost(0,1).Total<=5400);
        Assert.Equal(0,both.Review.Above90);
    }

    [Fact]
    public void DetourBudget()
    {
        // The extra path takes 2,100 s out and 3,300 s back at free flow.
        // Only the first round uses those costs. Positive running delays
        // subsequently put that path over budget even at subcritical flow.
        EmploymentFeedback Solve(double length) => Run(BoulevardGraph.FromDirected(
            [(0,0),(1,0),(0,1)],[(0,1,17000,10,1800),(1,0,32800,10,10000),
            (0,2,length,10,3000),(2,1,length,10,3000)],[(0,0),(1,1)],2,10,90),
            Pair(),NetworkMode.Both);
        var at=Solve(10400);
        Assert.Equal(3300,at.Plan.Congestion!.Free.Cost(0,1).Back,6);
        Assert.Equal(3600,at.Rounds[0].Placed,6);
        Assert.Equal(1800,at.Rounds[0].DetourLegs,6);
        Assert.True(at.Plan.Cost(0,1).Back>3300);
        Assert.Equal(1800,at.Review!.Filled,6);
        Assert.Equal(0,at.Rounds[^1].DetourLegs,6);
        // A longer detour cannot be hidden behind the shorter direct
        // commute in the OD average, even in the free-flow round.
        var over=Solve(10401);
        Assert.Equal(1800,over.Rounds[0].Placed,6);
        Assert.Equal(0,over.Rounds[0].DetourLegs,6);
        Assert.Equal(1800,over.Review!.Filled,6);
        Assert.Equal(0,over.Rounds[^1].DetourLegs,6);
        Assert.Equal(0,over.Departures[0].Total);
    }

    [Fact]
    public void Closure()
    {
        var closed=Run(Roads(0),Pair(),NetworkMode.Both);
        Assert.Equal(1800,closed.Review!.Filled,6);
        Assert.Equal(0,closed.Rounds[^1].DetourLegs);
        var cut=Run(Roads(3000,0),Pair(),NetworkMode.Both);
        Assert.Equal(3600,cut.Departures[0].NoReturnPath);
        Assert.Equal(0,cut.Review!.Filled);
        Assert.Equal(1800,Run(Roads(3000,length:30000),Pair(),NetworkMode.Both).Review!.Filled,6);
    }

    [Fact]
    public void Shopping()
    {
        var s=Pulse();
        s.ShoppingVisitsPercent=25;
        s.ShoppingCarModePercent=100;
        s.ShoppingOccupantsPerVehicle=1;
        s.ToWork.CopyTo(s.Shopping,0);
        var sites=Pair();
        sites[1]=sites[1] with { CommercialFloorM2=5000 };
        BlockStock[] stocks=[BlockStock.Full(new(0,3600,0,0),1980),BlockStock.Full(new(0,0,3600,0,0,3600),1980)];
        var a=EmploymentFeedback.Solve(Roads(0),sites,s,cityTurn:true,stocks:stocks,networkMode:NetworkMode.Shared);
        Assert.Equal(900,a.Plan.Economy![1].Customers,6);
        Assert.Equal(900,a.Review!.Filled,6);
        Assert.Equal(0,a.Review.ShoppingOverlap,6);
        Assert.Equal(0,a.Review.UnmetShopping,6);
        Assert.Equal(900,a.Plan.Economy[1].RetailFilled,6);
        Assert.Equal(900,a.Plan.Economy[0].ResidentPayTotal,6);
        s.WorkCarModePercent=0;
        var noCars=EmploymentFeedback.Solve(Roads(0),sites,s,cityTurn:true,stocks:stocks,networkMode:NetworkMode.Both);
        Assert.Equal(3600,noCars.Review!.Filled,6);
        Assert.Equal(0,noCars.Rounds[^1].DetourLegs);
    }

    [Fact]
    public void ReturnBypass()
    {
        var g=BoulevardGraph.FromDirected([(0,0),(1,0),(0,1)],
            [(0,1,100,10,10000),(1,0,100,10,1800),(1,2,300,10,3000),(2,0,300,10,3000)],
            [(0,0),(1,1)],2,10,90);
        var f=Run(g,Pair(),NetworkMode.Both);
        Assert.Equal(3600,f.Review!.Filled,6);
        Assert.Equal(1800,f.Rounds[^1].DetourLegs,6);
        Assert.InRange(f.Review.OutSeconds!.Value,30,31);
        Assert.True(f.Review.BackSeconds>=55);
        Assert.True(f.Plan.Cost(0,1).Back>f.Plan.Cost(0,1).Out);
    }

    [Fact]
    public void Retry()
    {
        var town=Town();
        town[0]=town[0] with { Jobs=1800 };
        town[1]=town[1] with { Jobs=1800 };
        var result=Run(Crossing(500),town,NetworkMode.Shared);
        Assert.True(result.Rounds[^1].Refilled>0);
        Assert.Equal(3600,result.Review!.Filled,6);
        Assert.Equal(0,result.Rounds[^1].Unresolved,6);
        Assert.Equal(500,result.Plan.Limited.Workplaces.Sum(row=>row.Where(t=>t.Destination>=2).Sum(t=>t.Workers)),6);
    }

    [Fact]
    public void EmptySites()
    {
        // The extra sites have identical access to the actual home and
        // workplace. Both directions must include the same bridge delay.
        var sites=Town();
        sites[0]=Site(3600,0);
        sites[1]=sites[3]=Site(0,0);
        sites[2]=Site(0,3600);
        var a=Run(Crossing(1800),sites,NetworkMode.Fixed);
        var plan=a.Plan;
        Assert.True(plan.Cost(0,2).Out>plan.Congestion!.Free.Cost(0,2).Out);
        Assert.Equal(plan.Cost(0,2),plan.Cost(1,2));
        Assert.Equal(plan.Cost(0,2),plan.Cost(0,3));
        Assert.Equal(plan.Cost(0,2),plan.Cost(1,3));
        Assert.Equal(0,plan.Limited.Assigned[1]);
        Assert.Equal(0,plan.Limited.WorkersAt(0,3));
    }

    [Fact]
    public void Audit()
    {
        var g=Roads(3000);
        var a=Run(g,Pair(),NetworkMode.Both);
        var b=Run(g,Pair(),NetworkMode.Both,cache:a);
        Assert.True(b.ReusedRoutes);
        Assert.Equal(a.Review,b.Review);
        var control=Run(g,Pair(),NetworkMode.Fixed,cache:a);
        Assert.Equal(Run(g,Pair(),NetworkMode.Fixed).Review,control.Review);
        Assert.Throws<InvalidOperationException>(()=>EmploymentFeedback.Solve(g,Pair(),Pulse(),networkMode:NetworkMode.Shared));
    }
}
