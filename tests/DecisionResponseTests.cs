using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock.Tests;

public sealed class DecisionResponseTests
{
    [Fact]
    public void EmploymentTransfer()
    {
        var s=Start(8,4);
        Place(s,0,0,400,300,100,200);
        Place(s,1,0,400,300,100,200);
        var p=s.City.Placements;
        var a=p[0].Stock!;
        var b=p[1].Stock!;
        var half=b.ActiveJobs.Scale(.5);
        p[1]=p[1] with { Stock=b with {Density=new(1,.5),ZonedJobs=half,BuiltJobs=half,ActiveJobs=half,Residents=300} };
        Assert.Equal(200,DecisionResponse.SwapEmployment(s.City,0,1));
        s.City.Reconcile(s.Library);
        Assert.Equal(half,p[0].Stock!.ActiveJobs);
        Assert.Equal(a.ActiveJobs,p[1].Stock!.ActiveJobs);
        Assert.Equal(a.Id,p[0].Stock!.Id);
        Assert.Equal(b.Id,p[1].Stock!.Id);
        Assert.Equal(400,p[0].Stock!.Residents);
        Assert.Equal(300,p[1].Stock!.Residents);
        Assert.Throws<InvalidDataException>(()=>DecisionResponse.SwapEmployment(s.City,0,1));
    }

    [Theory]
    [InlineData(false,92,124,105)]
    [InlineData(true,168,197,180)]
    public void Bypass(bool suburb,int first,int row,int end)
    {
        var s=Start(end+2,row+2);
        for (int x=first;x<end;x++) Place(s,x,row,100,50);
        BoulevardGraph Build()=>BoulevardGraph.FromParcels(TrafficDemand.CaptureParcels(s.City,s.Library),
            s.City.Traffic,s.ExitPlan());
        var before=Build();
        DecisionResponse.AddBypass(s,suburb);
        var after=Build();
        Assert.Equal(4,s.City.HighwayExits.Count);
        Assert.Contains(after.Links,l=>l.Kind==RoadKind.Highway);
        foreach (bool back in new[]{false,true})
            Assert.True(after.TimeTo(after.Route(0,back),end-first-1)<
                before.TimeTo(before.Route(0,back),end-first-1));
    }
}
