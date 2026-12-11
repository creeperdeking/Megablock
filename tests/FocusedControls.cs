using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public partial class FocusedTraffic
{
    [Fact]
    public void Observer_keeps_the_budget_used_before_commit()
    {
        var p = TrafficTimeTests.Fixture(5, 3600, 900);
        var run = AggregateRun.Start(p, 1, recordDetail: true);
        double prior = 0;
        bool positive = false;
        while (run.Advance())
        {
            PhysicalRunInput.Sending(p.Cells[0], prior, out double send, out double receive);
            Assert.Equal((prior, send, receive), run.TraceCellBudget(0));
            positive |= send > 0;
            prior = run.Cell(0);
        }
        Assert.True(positive);
    }

    [Fact]
    public void CommonGridBranchAndAccess()
    {
        var results = new List<object>();
        foreach (var (count, h) in new[] { (4,1.25), (8,1.25), (16,1.25), (0,1.25), (0,5d), (0,10d), (0,20d) })
        foreach (var cap in new[] { 0d, 1440d, 2160d })
        {
            var graph = BoulevardGraph.FromDirected(new[] { (0d,0d),(1d,0d),(2d,0d),(1d,-1d) },
                new[] { (0,1,384d,50/3.6,3600d),(1,2,384d,50/3.6,3600d),(1,3,384d,50/3.6,cap) },
                new[] { (0,0),(1,2),(2,3),(3,1) },4,10,30);
            ExogenousOffer[] offers = [new(0,1,true,false,0,300),new(0,2,true,false,0,300),
                new(3,1,true,false,0,480)];
            var p=CommodityLtmTests.Compile(graph,offers,h:h);
            if(count>0) p=PhysicalRunInput.Compile(p.Demand,p.Settings,new PhysicalOptions {
                Offers=offers, Resolution=new CtmResolution { CellTargetMeters=384d/count,
                    MaxStepSeconds=h,MatchLinkTriangle=true } });
            Assert.Null(p.Failure);
            IOutboundRun run=count==0 ? new MulticommodityLtmRun(p,new LtmOptions {
                StepCap=h,Bins=4,CheckEveryStep=true }) : AggregateRun.Start(p,4);
            while(run.Advance()) { }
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
            results.Add(new { count,h,cap, r.Scheduled,r.Arrivals,r.Road,r.Queued,r.Residual,r.Roundoff,
                peak=r.Time.PeakQueue.Max(),r.Time.Total, r.Time.SourceAdmitted,
                through=r.Arrival(1,0,0),turn=r.Arrival(2,0,0),at600=r.DischargeOf(0,0) });
        }
        if(Environment.GetEnvironmentVariable("FOCUS7D")=="1")
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root,"controls.json"),JsonSerializer.Serialize(results,Json));
        }
    }
}
