using Xunit;

namespace Megablock.Tests;

public class FocusedControls(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void CommonGridBranchAndAccess()
    {
        foreach (double h in new[] { 5d, 10d })
        foreach (var cap in new[] { 0d, 1440d, 2160d })
        {
            var graph = BoulevardGraph.FromDirected(new[] { (0d,0d),(1d,0d),(2d,0d),(1d,-1d) },
                new[] { (0,1,384d,50/3.6,3600d),(1,2,384d,50/3.6,3600d),(1,3,384d,50/3.6,cap) },
                new[] { (0,0),(1,2),(2,3),(3,1) },4,10,30);
            ExogenousOffer[] offers = [new(0,1,true,false,0,300),new(0,2,true,false,0,300),
                new(3,1,true,false,0,480)];
            var p=CommodityLtmTests.Compile(graph,offers);
            Assert.Null(p.Failure);
            var run = new MulticommodityLtmRun(p,new LtmOptions {
                StepCap=h,Bins=4,CheckEveryStep=true });
            while (run.Advance())
            {
                Assert.InRange(run.Boundaries.Enter[1], 0, h + 1e-9);
                Assert.InRange(run.Boundaries.Enter[2], 0, h * cap / 3600 + 1e-9);
            }
            var r=run.Finish();
            Assert.False(r.Failed,r.Failure);
            Assert.Equal(h,r.StepSeconds);
            Assert.InRange(Math.Abs(r.Residual),0,1e-7);
            Assert.True(r.Arrival(1,0,0)>0);
            if(cap==0)
            {
                Assert.Equal(0d,r.Arrival(2,0,0));
                Assert.True(r.Queued>0);
            }
            else Assert.InRange(r.Arrivals,1079.999,1080.001);
            output.WriteLine($"step {h}, cap {cap}, exits {r.DischargeOf(0,0)}, wait {r.QueueVehicleSeconds}");
            if (cap == 1440)
                Assert.InRange(Math.Abs(r.DischargeOf(0,0) - (h == 5 ? 288.75 : 307.74)), 0, 0.01);
        }
    }
}
