using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public sealed partial record EmploymentFeedback
    {
        // GP-174 runs only in the test assembly. Do not write a speed
        // assumption into the graph, free-flow screen or shopping estimates.
        [ThreadStatic] internal static (int Percent,bool AfterOffers)? WorkStart;
        static partial void StudyWorkStart(WorkNetwork? network,AccessRoutes routes,bool afterOffers,
            ref GateDelay[]? expected,ref WorkAccess.MarketOpening? opening,CancellationToken token)
        {
            if (WorkStart is not {} start || start.AfterOffers!=afterOffers || start.Percent==100) return;
            if (expected!=null || network==null || network.DetourBounds!=null || start.Percent is <=0 or >100)
                throw new InvalidOperationException("Expected a cold solve with full work routing.");
            double extra=100d/start.Percent-1;
            expected=new GateDelay[routes.Gates];
            for (int l=0;l<routes.Links;l++)
            {
                double delay=routes.Graph.Links[l].TimeSeconds*extra;
                expected[l]=new(delay,delay);
            }
            if (!afterOffers) return; // Let the ordinary opening price work.
            if (opening==null) throw new InvalidOperationException("Missing economic opening.");
            var cost=network.Times(expected,token);
            opening=opening with { Out=cost.Out,Back=cost.Back };
        }
    }
}

namespace Megablock.Tests
{
    public sealed class WorkStartStudy
    {
        private static readonly string[] Cases=["local","divided","connected","narrow","wide","long"];
        private static readonly (int Percent,bool Late)[] Starts=[(100,false),(80,false),(60,false),
            (50,false),(40,false),(50,true)];

        private static EditorSession City(string name)
        {
            var s=Start(64,4);
            switch (name)
            {
                case "local":
                    for (int y=0;y<4;y++)
                    for (int x=0;x<6;x++) Place(s,x,y,1200,500,100,550);
                    break;
                case "divided":
                case "connected":
                    for (int y=0;y<4;y++)
                    for (int x=0;x<8;x++)
                        Place(s,x<4 ? x : x+2,y,4000,x>=4 ? 3500 : 0,200,2000);
                    Bridge(s,3,7,2,name=="connected");
                    break;
                case "narrow":
                case "wide":
                    for (int x=0;x<12;x++)
                        Place(s,x,0,x<6 ? 6000 : 0,x>=6 ? 3200 : 0,150,x<6 ? 2600 : 0);
                    var sites=TrafficDemand.CaptureParcels(s.City,s.Library);
                    foreach (var road in PerimeterRoad.Edges(sites,null).Where(r=>!r.Vertical))
                        Assert.True(s.SetPerimeterLanes(road,name=="wide" ? 3 : 1));
                    break;
                case "long":
                    for (int x=0;x<64;x++)
                        Place(s,x,0,x%16==0 ? 4000 : 0,x%16==3 ? 3400 : 0,100,x%16==0 ? 1800 : 0);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(name));
            }
            s.City.Reconcile(s.Library);
            return s;
        }

        private sealed record Run(EmploymentFeedback Turn,WorkAccess Opening,double Seconds,long Bytes);

        private static Run Forecast(EditorSession s,int percent,bool late=false,Action<WorkAccess>? inspect=null)
        {
            WorkAccess? first=null;
            EmploymentFeedback.WorkStart=(percent,late);
            EmploymentFeedback.InspectOpening=a=>{ first=a; inspect?.Invoke(a); };
            try
            {
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                var result=new TurnSnapshot(s.City,s.Library).CalculateTurn();
                double seconds=Stopwatch.GetElapsedTime(start).TotalSeconds;
                bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
                Assert.True(result.Fractional && result.NetworkMode==NetworkMode.Spillback && result.Plan.ShoppingFeedback);
                Assert.NotNull(result.Growth);
                Assert.NotNull(first);
                return new(result,first,seconds,bytes);
            }
            finally
            {
                EmploymentFeedback.InspectOpening=null;
                EmploymentFeedback.WorkStart=null;
            }
        }

        [Fact]
        public void ColdAndWarm()
        {
            var s=City("local");
            // Shopping prices belong to a mutable market. Read them before
            // feedback, while the two openings still represent the same day.
            static double[] Shopping(WorkAccess a) =>
                (from h in Enumerable.Range(0,a.Parcels.Length)
                 from j in Enumerable.Range(0,a.Parcels.Length) select a.ShopTime(h,j)).ToArray();
            double[]? shops=null;
            var normal=Forecast(s,100,inspect:a=>shops=Shopping(a));
            var half=Forecast(s,50,inspect:a=>Assert.Equal(shops,Shopping(a)));
            var late=Forecast(s,50,true);
            Assert.False(half.Turn.Warm);
            Assert.Equal(normal.Turn.Departures,half.Turn.Departures);
            Assert.Equal(normal.Opening.Economy!.Select(e=>e.OfficePay),late.Opening.Economy!.Select(e=>e.OfficePay));
            var free=normal.Turn.Plan.Congestion!.Free;
            var gates=free.Network.Gates;
            bool longer=false;
            for (int h=0;h<gates.Length;h++)
            for (int j=0;j<gates.Length;j++)
            {
                var cost=free.Cost(h,j);
                Assert.Equal(cost,half.Turn.Plan.Congestion!.Free.Cost(h,j));
                var baseline=normal.Opening.Cost(h,j);
                var trial=half.Opening.Cost(h,j);
                double access=gates[h].ConnectorSeconds+gates[j].ConnectorSeconds;
                Assert.Equal(baseline.Out+(h==j ? 0 : cost.Out-access),trial.Out,7);
                Assert.Equal(baseline.Back+(h==j ? 0 : cost.Back-access),trial.Back,7);
                Assert.Equal(trial,late.Opening.Cost(h,j));
                longer|=trial.Total>baseline.Total+1;
            }
            Assert.True(longer);
            var snap=new TurnSnapshot(s.City,s.Library);
            Assert.True(snap.Commit(s,snap.CalculateTurn()));
            var a=Forecast(s,100);
            var b=Forecast(s,50);
            Assert.True(a.Turn.Warm && b.Turn.Warm);
            Assert.Equal(a.Turn.Review,b.Turn.Review);
            Assert.Equal(a.Turn.Expectations.Delays,b.Turn.Expectations.Delays);
            Assert.Equal(a.Turn.Expectations.Shopping,b.Turn.Expectations.Shopping);
        }

        private static (int Active,int Opening,int Final,int Reopened,double Hires) Coverage(Run run)
        {
            var a=run.Turn.Plan;
            int active=0,opening=0,final=0,reopened=0;
            double hires=0;
            for (int h=0;h<a.Parcels.Length;h++)
            for (int j=0;j<a.Parcels.Length;j++)
            {
                if (a.Workforce[h]<=0 || a.Jobs[j]<=0) continue;
                active++;
                bool before=run.Opening.Cost(h,j).CanHire(true);
                bool after=a.Cost(h,j).CanHire(true);
                if (before) opening++;
                if (after) final++;
                if (before || !after) continue;
                reopened++;
                hires+=a.Limited.WorkersAt(h,j);
            }
            return (active,opening,final,reopened,hires);
        }

        [Fact]
        public void Recovery()
        {
            var s=City("long");
            var normal=Forecast(s,100);
            var half=Forecast(s,50);
            Assert.Equal(normal.Turn.Departures,half.Turn.Departures);
            var counts=Coverage(half);
            Assert.True(counts.Opening<Coverage(normal).Opening);
            Assert.True(counts.Reopened>0 && counts.Hires>0);
        }

        private static string Digest(object value)=>Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(value)));

        private static object Measure(Run run,string name)
        {
            var t=run.Turn;
            var a=t.Plan;
            var r=t.Review!;
            var e=a.Limited;
            var b=t.Behaviour!;
            var coverage=Coverage(run);
            Assert.False(t.Warm);
            Assert.InRange(t.Rounds.Length,1,30);
            Assert.InRange(Math.Abs(a.Workforce.Sum()-r.Filled-e.Unmatched.Sum()-e.Residual.Sum()),0,1e-6);
            Assert.InRange(Math.Abs(a.Jobs.Sum()-r.Filled-e.Vacant.Sum()),0,1e-6);
            Assert.InRange(a.Congestion!.MaxServiceExcess,0,1e-7);
            double crossing=0,west=0,westUnmet=0;
            for (int h=0;h<a.Parcels.Length;h++)
            {
                Assert.InRange(e.Assigned[h],0,a.Workforce[h]+1e-6);
                Assert.InRange(e.Vacant[h],-1e-6,a.Jobs[h]+1e-6);
                if (a.Parcels[h].X<4*Side)
                {
                    west+=e.Assigned[h];
                    westUnmet+=a.Economy![h].Unmet+a.Economy[h].Unresolved;
                }
                foreach (var (j,w) in e.Workplaces[h])
                {
                    Assert.True(w>0 && a.Cost(h,j).CanHire(true));
                    if (a.Parcels[h].X<4*Side && a.Parcels[j].X>=6*Side) crossing+=w;
                }
            }
            if (name=="divided") Assert.Equal(0,crossing);
            if (name=="connected") Assert.True(crossing>0);
            return new
            {
                sites=a.Parcels.Length,updates=t.Rounds.Length,t.Settled,
                openingHires=run.Opening.Limited.Assigned.Sum(),coverage.Active,coverage.Opening,
                coverage.Final,coverage.Reopened,coverage.Hires,
                offerHash=Digest(run.Opening.Economy!.Select(x=>new {x.OfficePay,x.Variety,x.BasketPrice})),
                departures=t.Departures.Sum(x=>x.People),b.Workforce,unmatched=e.Unmatched.Sum(),
                unresolved=e.Residual.Sum(),vacancies=e.Vacant.Sum(),review=r,
                b.ServedVisits,b.UnservedVisits,b.ShopSecondsPerDay,
                denied=a.Economy!.Sum(x=>x.RoadDenied),west,westUnmet,crossing,
                delayHours=t.Rounds[^1].Outcomes!.DelayHours,
                rounds=t.Rounds.Select(x=>new {x.Placed,x.Unmatched,x.Unresolved,x.RawOverBudget,
                    x.LostPairs,x.RestoredPairs,x.Outcomes!.MeanSeconds,x.Outcomes.DelayHours,
                    stable=x.Outcomes.Window?.Stable})
            };
        }

        [TrafficBenchmark]
        public void Compare()
        {
            var dir=Path.Combine(TrafficStudy.Folder,"work-start");
            Directory.CreateDirectory(dir);
            // Warm up outside the timer. Rotate starting speeds between
            // cities and repeats. Each preview takes a fresh cold snapshot.
            Forecast(City("local"),100);
            for (int i=0;i<Cases.Length;i++)
            {
                string name=Cases[i];
                var s=City(name);
                string Input()=>Digest(new {city=Hash(s),s.City.PerimeterRoads});
                string hash=Input();
                var prior=new Dictionary<int,string>();
                WorkerDeparture[]? exits=null;
                for (int repeat=0;repeat<3;repeat++)
                for (int k=0;k<Starts.Length;k++)
                {
                    int slot=(k+i+2*repeat)%Starts.Length;
                    var (percent,late)=Starts[slot];
                    var run=Forecast(s,percent,late);
                    var result=Measure(run,name);
                    string digest=Digest(result);
                    exits??=run.Turn.Departures;
                    Assert.Equal(exits,run.Turn.Departures);
                    Assert.Equal(hash,Input());
                    if (repeat>0) Assert.Equal(prior[slot],digest);
                    prior[slot]=digest;
                    var row=new { name,hash,percent,late,repeat,run.Seconds,run.Bytes,digest,result };
                    File.WriteAllText(Path.Combine(dir,$"{name}-{slot}-{repeat}.json"),JsonSerializer.Serialize(row));
                }
            }
        }
    }
}
