using Xunit;

namespace Megablock.Tests;

public sealed class DistrictBidTests
{
    private static (int Count,AssignmentRows Trips,double[] Workers,double[] Jobs,SimulationProfile Profile)
        Clear(double secondTime=5400, bool office=false, double premium=0,
            double limit=12, bool trial=false,bool restrictSecondHome=true, double retained=0)
    {
        TrafficParcel[] sites=[
            new(0,0,256,256,12,0,0), new(256,0,256,256,8,0,0),
            new(512,0,256,256,0,4,0), new(768,0,256,256,0,8,0)
        ];
        double[] workers=[12-retained,8,0,0],jobs=[4,8];
        var free=TravelTable.Create(4,false);
        var bounds=new TurnAccessibility(sites,free,free,default)
            {Districts=new(sites,free,workers,1200,1,default)};
        var am=TravelTable.Create(4,false);
        var pm=TravelTable.Create(4,false);
        am[0][2]=am[0][3]=1800;
        pm[0][2]=3300;
        pm[0][3]=secondTime-1800;
        if (restrictSecondHome) pm[1][3]=double.PositiveInfinity;
        var index=new EmploymentCandidates(am,pm,bounds,default,true);
        index.BeginTier(0,[(2,false,4),(3,office,8)],workers,(_,_)=>true,default,premium:[0,premium]);
        var pools=index.BidPools(jobs)!;
        var bids=new PayBids(4,2,(h,k)=>h==1 ? 8 : k==1 ? limit : 12);
        if (retained>0) bids.Book(0,1,retained);
        var scratch=new TurnWorkspace.ProposalScratch();
        scratch.Prepare(4,2,true);
        var trips=new AssignmentRows(4,2);
        var profile=new SimulationProfile();
        var rules=new EmploymentCandidates.Restrictions(trial ? [[false,true],[false,false],[],[]] : null,null);
        int count=profile.Measure(()=>pools.Clear(workers,(double[])workers.Clone(),jobs,1200,
            default,bids,index,trips,scratch,rules));
        for (int h=0;h<2;h++)
        {
            double total=0;
            for (int k=0;k<2;k++)
            {
                double w=trips.Get(h,k);
                if (w>0) Assert.True(index.Allows(h,k));
                double booked=w+(h==0 && k==1 ? retained : 0);
                if (booked>0) Assert.Equal(booked,bids.Secured(h,k),7);
                total+=w;
            }
            Assert.Equal(h==0 ? 12-retained : 8,total+workers[h],7);
        }
        for (int k=0;k<2;k++)
            Assert.Equal(k==0 ? 4 : 8,jobs[k]+trips.Get(0,k)+trips.Get(1,k),7);
        return (count,trips,workers,jobs,profile);
    }

    [Fact]
    public void LiveDefaultPoolsDenseCompletion()
    {
        const int n=1600;
        var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i%40*256,i/40*256,256,256,
            i==0 ? n : 0,i==0 ? 0 : 1,0)).ToArray();
        var workers=new double[n];
        workers[0]=n;
        var free=TravelTable.Create(n,false);
        var settings=new TrafficSettings();
        Assert.Null(EmploymentDistricts.Build(sites[..1500],free,workers,settings,default));
        var grid=EmploymentDistricts.Build(sites,free,workers,settings,default);
        Assert.NotNull(grid);
        Assert.Equal(1500,grid.Count);
        Assert.False(grid.WeightsOnly);
        var bounds=new TurnAccessibility(sites,free,free,default) { Districts=grid };
        var candidates=new EmploymentCandidates(free,free,bounds,default,live:true);
        var slots=Enumerable.Range(1,n-1).Select(j=>(j,false,1d)).ToList();
        candidates.BeginTier(0,slots,workers,(_,_)=>true,default,premium:new double[n-1]);
        var profile=new SimulationProfile();
        var result=profile.Measure(()=>TrafficDemand.AllocateCapacity(workers,
            Enumerable.Repeat(1d,n-1).ToArray(),candidates.Allows,(_,_)=>0,1200,default,false,
            bids:new PayBids(n,n-1,(_,_)=>n),candidates:candidates,
            restrictions:new EmploymentCandidates.Restrictions(null,null)));
        Assert.True(profile.Counts["pooled wage weights"]>0);
        Assert.False(profile.Counts.ContainsKey("hierarchical factors"));
        Assert.Equal(n-1,result.Assigned[0],6);
        Assert.Equal(1,result.Unmatched[0]+result.Residual[0],6);
        Assert.All(result.Vacant,value=>Assert.Equal(0,value,6));
    }

    [Fact]
    public void MixedCompetition()
    {
        var result=Clear();
        // Home zero bids 12 on both slots. Home one can bid 8 on slot zero
        // alone. Its four openings are shared with pooled demand of four.
        Assert.Equal(2,result.Count);
        Assert.Equal(1,result.Profile.Counts["pooled wage weights"]);
        Assert.Equal(4d/3,result.Trips.Get(0,0),7);
        Assert.Equal(8,result.Trips.Get(0,1),7);
        Assert.Equal(8d/3,result.Trips.Get(1,0),7);
        Assert.Equal(0,result.Trips.Get(1,1));
        var both=Clear(restrictSecondHome:false);
        Assert.Equal(2,both.Count);
        Assert.Equal(2,both.Profile.Counts["pooled wage weights"]);
        Assert.Equal(3,both.Profile.Counts["district pass slot bookings"]);
        Assert.Equal(4.8,both.Workers[0],7);
        Assert.Equal(3.2,both.Workers[1],7);
        Assert.Equal(both.Workers,Clear(restrictSecondHome:false).Workers);
    }

    [Fact]
    public void GuardRails()
    {
        Assert.Equal(0,Clear(5401).Trips.Get(0,1));
        Assert.Equal(0,Clear(double.NaN).Trips.Get(0,1));
        Assert.Equal(0,Clear(trial:true).Trips.Get(0,1));
        Assert.Equal(3,Clear(4799).Count);
        Assert.Equal(3,Clear(office:true).Count);
        Assert.Equal(3,Clear(premium:10).Count);
        var capped=Clear(limit:4,retained:2);
        Assert.Equal(1,capped.Profile.Counts["pooled wage weights"]);
        Assert.InRange(capped.Trips.Get(0,0)+capped.Trips.Get(0,1),0,2.0000001);
    }
}
