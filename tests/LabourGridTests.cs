using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial record EmploymentFeedback
    {
        [ThreadStatic] internal static Action<WorkAccess>? InspectOpening;
        static partial void AuditOpeningMarket(WorkAccess current,CancellationToken token)
            => InspectOpening?.Invoke(current);
    }
}

namespace Megablock.Tests
{
    public sealed class LabourGridTests
    {
        [Theory]
        [InlineData(false,false,false)]
        [InlineData(true,false,false)]
        [InlineData(false,false,true)]
        [InlineData(false,true,true)]
        public void OpeningPreservesTheBridgeConstraint(bool hierarchical,bool districtBids,bool wide)
        {
            double Crossing(bool connected)
            {
                int side=wide ? 10 : 4;
                var s=Start(2*side+2,side);
                for (int y=0;y<side;y++)
                for (int x=0;x<2*side;x++)
                    Place(s,x<side ? x : x+2,y,wide ? 5000 : 4000,x>=side ? 3500 : 0,wide ? 500 : 200,2000);
                Bridge(s,side-1,side+3,side/2,connected);
                s.City.Reconcile(s.Library);
                int calls=0;
                double crossing=0;
                EmploymentFeedback.InspectOpening=a=>{
                    calls++;
                    var filled=new double[a.Parcels.Length];
                    for (int h=0;h<filled.Length;h++)
                    {
                        var row=a.Limited.Workplaces[h];
                        Assert.Equal(a.Limited.Assigned[h],row.Sum(p=>p.Workers),6);
                        Assert.True(a.Limited.Assigned[h]<=a.Workforce[h]+1e-6);
                        foreach (var (j,w) in row)
                        {
                            Assert.True(w>0 && a.Cost(h,j).CanHire(true));
                            filled[j]+=w;
                            if (a.Parcels[h].X<side*Side && a.Parcels[j].X>=(side+2)*Side) crossing+=w;
                        }
                    }
                    for (int j=0;j<filled.Length;j++) Assert.True(filled[j]<=a.Jobs[j]+1e-6);
                };
                try
                {
                    EmploymentDistricts.Target=districtBids ? 55 : hierarchical ? 8 : null;
                    EmploymentDistricts.StudyWeights=hierarchical;
                    var profile=new SimulationProfile();
                    var turn=profile.Measure(()=>new TurnSnapshot(s.City,s.Library).CalculateTurn());
                    if (hierarchical)
                    {
                        Assert.True(profile.Counts["hierarchical factors"]>0);
                        Assert.True(profile.Counts["hierarchical active pairs"]>profile.Counts["hierarchical factors"]);
                        Assert.True(profile.Stages["hierarchical work weights"].Calls>1);
                    }
                    else Assert.False(profile.Counts.ContainsKey("hierarchical factors"));
                    if (districtBids && connected)
                    {
                        Assert.True(profile.Counts.GetValueOrDefault("pooled wage weights")>0);
                        Assert.True(profile.Counts["candidates combined"]>profile.Counts["pooled wage weights"]);
                    }
                    Assert.True(turn.Fractional && turn.NetworkMode==NetworkMode.Spillback && turn.Plan.ShoppingFeedback);
                    Assert.Equal(1,calls);
                }
                finally { EmploymentFeedback.InspectOpening=null; EmploymentDistricts.Target=null; EmploymentDistricts.StudyWeights=false; }
                return crossing;
            }
            Assert.Equal(0,Crossing(false));
            Assert.True(Crossing(true)>0);
        }
    }
}
