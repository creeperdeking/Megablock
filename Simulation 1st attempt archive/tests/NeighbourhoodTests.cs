using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

// Each treatment starts again from the same year. Compare a district with
// its own counterfactual, never with the next year of a different scenario.
public sealed class NeighbourhoodTests
{
    private static EmploymentFeedback Advance(EditorSession s,NetworkMode mode=NetworkMode.Spillback)
    {
        s.City.Reconcile(s.Library);
        var opening=s.City.Placements.Sum(p=>p.Stock!.Residents);
        var snapshot=new TurnSnapshot(s.City,s.Library);
        var turn=snapshot.Calculate(networkMode:mode,fractional:mode==NetworkMode.Spillback,evolve:true);
        Assert.True(snapshot.Commit(s,turn));
        var growth=turn.Growth!.Total;
        var a=turn.Plan;
        var m=a.Limited;
        Assert.Equal(opening+growth.Vital.Net+growth.Arrivals,s.City.Placements.Sum(p=>p.Stock!.Residents)
            +turn.Departures.Sum(d=>d.People)+growth.Migration.RetireesLeft,5);
        Assert.Equal(a.Jobs.Sum(),m.Assigned.Sum()+m.Vacant.Sum(),5);
        Assert.Equal(a.Workforce.Sum(),m.Assigned.Sum()+m.Unmatched.Sum()+m.Residual.Sum(),5);
        Assert.Equal(a.Shops!.Demand.Sum(),turn.Behaviour!.ServedVisits+turn.Behaviour.UnservedVisits,5);
        Assert.InRange(a.Congestion!.MaxServiceExcess,0,1e-7);
        return turn;
    }

    [Fact]
    public void DividedTown()
    {
        EmploymentFeedback Run(bool connect,NetworkMode mode)
        {
            var s=Start(8,1);
            Place(s,0,0,1000,homes:400);
            Place(s,4,0,offices:500);
            Bridge(s,1,4,0,connect);
            return Advance(s,mode);
        }
        foreach (var mode in new[] { NetworkMode.Spillback,NetworkMode.Reroute,NetworkMode.QueuedBoth })
        {
            var a=Run(false,mode);
            var b=Run(true,mode);
            Assert.Equal(0,a.Review!.Filled);
            Assert.True(a.Departures[0].NoReturnPath>0);
            Assert.True(b.Review!.Filled>0);
            Assert.Equal(0,b.Departures[0].NoReturnPath);
        }
    }

    [Fact]
    public void CommuterCorridor()
    {
        EmploymentFeedback Run(int centre)
        {
            var s=Start(15,1);
            Place(s,0,0,1000,homes:400);
            for (int i=1;i<=14;i++) Place(s,i,0,offices:i==centre ? 500 : 0);
            return Advance(s);
        }
        var a=Run(14);
        var b=Run(1);
        Assert.True(b.Review!.MeanSeconds<a.Review!.MeanSeconds);
        Assert.True(b.Review.Filled>=a.Review.Filled-1e-6);
    }

    [Fact]
    public void SecondCentre()
    {
        EmploymentFeedback Run(bool split)
        {
            var s=Start(15,1);
            Place(s,0,0,1000,homes:400);
            Place(s,14,0,1000,homes:400);
            for (int i=1;i<14;i++)
                Place(s,i,0,offices:i==1 ? split ? 500 : 1000 : i==13 && split ? 500 : 0);
            return Advance(s);
        }
        var a=Run(false).Plan.Limited;
        var b=Run(true).Plan.Limited;
        Assert.True(b.WorkersAt(1,14)>0);
        Assert.True(b.MeanSeconds(1)<a.MeanSeconds(1));
    }

    [Fact]
    public void ScarceJobs()
    {
        EmploymentFeedback Run(int jobs)
        {
            var s=Start(3,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:jobs);
            Place(s,2,0,1000,homes:400);
            return Advance(s);
        }
        var a=Run(100);
        var b=Run(300);
        Assert.InRange(a.Review!.Filled,1,100+1e-6);
        Assert.True(b.Review!.Filled>a.Review.Filled);
        Assert.True(b.Plan.Limited.Unmatched.Sum()<a.Plan.Limited.Unmatched.Sum());
        Assert.Equal(0,a.Departures.Sum(d=>d.People));
    }

    [Fact]
    public void SkilledDistrict()
    {
        EmploymentFeedback Run(bool trained)
        {
            var s=Start(2,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:500);
            var p=s.City.Placements;
            Levels high=new(0,0,0,0,1);
            p[0]=p[0] with { Stock=p[0].Stock! with {
                Skills=new(0,0,WorkerWeights:trained ? high : new Levels(1,0,0,0,0)) } };
            p[1]=p[1] with { Stock=p[1].Stock! with { Skills=new(0,0,JobWeights:high) } };
            return Advance(s);
        }
        var a=Run(false);
        var b=Run(true);
        Assert.Equal(0,a.Review!.Filled);
        Assert.Equal(0,a.Departures.Sum(d=>d.People));
        Assert.True(b.Review!.Filled>0);
    }

    [Fact]
    public void ParkingDesert()
    {
        EmploymentFeedback Run(bool provide)
        {
            var s=Start(2,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:500);
            if (!provide)
                foreach (var p in s.City.Placements)
                {
                    var design=s.Library.Find(p.TemplateId)!;
                    design.ApplyStats(design.Stats with { DesignParking=new ParkingSupply() });
                }
            return Advance(s);
        }
        var a=Run(false);
        var b=Run(true);
        Assert.Equal(0,a.Review!.Filled);
        Assert.Equal(0,a.Departures.Sum(d=>d.People));
        Assert.True(b.Review!.Filled>0);
    }

    [Fact]
    public void VillageShops()
    {
        EmploymentFeedback Run(int shops)
        {
            var s=Start(3,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:100);
            Place(s,2,0,shops:shops);
            return Advance(s);
        }
        var a=Run(0).Behaviour!;
        var b=Run(150).Behaviour!;
        Assert.Equal(0,a.ServedVisits);
        Assert.True(b.ServedVisits>0);
        Assert.True(b.UnservedVisits<a.UnservedVisits);
    }

    [Fact]
    public void RetirementDistrict()
    {
        (double Waiting,double Left) Run(bool open)
        {
            var s=Start(3,1);
            Place(s,0,0,100,homes:100);
            var p=s.City.Placements[0];
            s.City.Placements[0]=p with { Stock=p.Stock! with { Population=MigrationTests.Age(2020,70) } };
            Place(s,1,0,shops:open ? 150 : 0);
            Place(s,2,0,1000,offices:150,homes:400);
            var first=Advance(s).Growth!.Changes[0].Migration;
            Assert.Equal(0,first.RetireesLeft);
            return (first.RetireesWaiting,Advance(s).Growth!.Changes[0].Migration.RetireesLeft);
        }
        var a=Run(false);
        var b=Run(true);
        Assert.True(b.Waiting<a.Waiting);
        Assert.True(b.Left<a.Left);
    }

    [Fact]
    public void ZonedExtension()
    {
        EmploymentFeedback Run(bool zone)
        {
            var s=Start(3,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:100);
            Place(s,2,0,offices:zone ? 500 : 0,built:0);
            return Advance(s);
        }
        var a=Run(false);
        var b=Run(true);
        Assert.Equal(a.Review!.Filled,b.Review!.Filled,6);
        Assert.Equal(0,b.Plan.Jobs[2]);
        Assert.Equal(0,a.Growth!.Changes[2].Openings);
        Assert.True(b.Growth!.Changes[2].Openings>0);
    }

    [Fact]
    public void OverbuiltSuburb()
    {
        double Run(double built)
        {
            var s=Start(3,1);
            Place(s,0,0,1000,homes:400);
            Place(s,1,0,offices:100);
            Place(s,2,0,homes:1000,built:built);
            Assert.Equal(0,Advance(s).Growth!.Changes[2].HomesRemoved);
            return Advance(s).Growth!.Changes[2].HomesRemoved;
        }
        Assert.Equal(0,Run(0));
        Assert.True(Run(1)>0);
    }
}
