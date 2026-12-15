using System.Diagnostics;
using System.Text.Json;
using Xunit;
using static Megablock.Tests.ReferenceCities;

namespace Megablock
{
    public readonly partial record struct Commute
    {
        [ThreadStatic] internal static bool StudyUnlimitedHiring;
        [ThreadStatic] internal static bool StudyUnlimitedSplits;
        static partial void StudyLimit(ref double seconds,bool split)
        {
            if (StudyUnlimitedHiring && (!split || StudyUnlimitedSplits)) seconds=double.PositiveInfinity;
        }
    }

    internal sealed partial class WorkNetwork
    {
        // Observe has just priced the submitted route shares. Read both
        // legs separately, as in CommuteReview, without another sweep.
        internal double LegError(WorkAccess a,int h,int j) =>
            Math.Abs(_out.Get(h,j).Time-a.Outward[h][j])+Math.Abs(_back.Get(h,j).Time-a.Homeward[h][j]);
    }

    internal sealed partial class EconomicMonitor
    {
        [ThreadStatic] internal static Action<WorkAccess,WorkNetwork,CongestionEstimate,PopulationProfile?[],
            WorkerDeparture[],BlockOutcome[],EconomicRound,VitalChange[]>? OnRound;
        partial void TraceRound(WorkAccess plan,WorkNetwork network,CongestionEstimate pressure,
            PopulationProfile?[] ages,WorkerDeparture[] exits,BlockOutcome[] blocks,EconomicRound outcome) =>
            OnRound?.Invoke(plan,network,pressure,ages,exits,blocks,outcome,events);
    }
}

namespace Megablock.Tests
{
    public sealed class DecisionStudy
    {
        private static readonly JsonSerializerOptions Json=new() { WriteIndented=true };

        // Derive the same household offers and growth decisions as the real
        // close. Do not consume the live behaviour sample or commit this copy.
        private static DevelopmentPlan Project(EditorSession s,WorkAccess a,PopulationProfile?[] ages,
            WorkerDeparture[] exits,VitalChange[] events)
        {
            var p=s.City.Placements.ToArray();
            int year=s.City.Year+2;
            var stats=p.Select(x=>s.Library.Find(x.TemplateId)!.Stats).ToArray();
            var floor=stats.Select(x=>x.UsableFloorBySize).ToArray();
            var profiles=new PopulationProfile?[p.Length];
            var offers=new List<MoveBid>?[p.Length];
            var stocks=p.Select(x=>x.Stock!).ToArray();
            var reports=CensusReport.Estimate(a,stocks,year,ages,exits,events,floor,default,true,profiles,offers:offers);
            var view=new EmploymentFeedback(a,new("",[]),[],false,false,0)
            {
                Population=profiles,Departures=exits,VitalChanges=events,Census=reports,
                DemographyPaused=TurnSnapshot.PauseDemography,
                Fractional=true,NetworkMode=NetworkMode.Spillback
            };
            return DevelopmentPlan.Project(view,stocks,offers,year,default,stats.Select(x=>x.Parking).ToArray(),
                HousingPolicy.Equity,floor,true);
        }

        // Preserve the population, job and retail densities on a shorter
        // grid. The same two exits serve a tenth of the population.
        internal static EditorSession District(Layout layout,bool infill=false)
        {
            var s=Start(22,10);
            for (int y=0;y<10;y++)
            for (int x=0;x<20;x++)
            {
                bool home=(x+y)%2==0;
                bool shop=!home && x%5==2;
                bool office=!home && !shop && x>=13 && x<=17;
                // Zone previously empty sites without adding any residents,
                // workplaces, built floor or streets to the opening city.
                if (infill && !home && !office && !shop)
                {
                    bool housing=(x/5+y/2)%2==0;
                    Place(s,x<10 ? x : x+2,y,offices:housing ? 0 : 15000,homes:housing ? 4000 : 0,built:0);
                }
                else Place(s,x<10 ? x : x+2,y,home ? 10000 : 0,office ? 15000 : 0,shop ? 10000 : 0,home ? 4000 : 0);
            }
            Bridge(s,9,13,5,layout==Layout.Connected);
            s.City.Reconcile(s.Library);
            return s;
        }

        private static void Measure(Layout layout,bool district=false,bool stopping=false,bool infill=false)
        {
            var s=district ? District(layout,infill) : Metro(layout);
            int divide=(district ? 10 : 25)*Side;
            var city=s.City;
            bool unlimited=Commute.StudyUnlimitedHiring;
            if (unlimited) Assert.True(district);
            bool unlimitedSplits=Commute.StudyUnlimitedSplits;
            var folder=Path.Combine(TrafficStudy.Folder,unlimitedSplits ? "district-unlimited" :
                unlimited ? "district-hiring-only" : district ? "district" : "metro",layout.ToString());
            if (stopping) folder=Path.Combine(folder,infill ? "infill" : "stopping");
            Directory.CreateDirectory(folder);
            void Save(string key,object value) =>
                File.WriteAllText(Path.Combine(folder,key+".json"),JsonSerializer.Serialize(value,Json));
            var hash=Hash(s);
            Save("input",new {hash,city.Year,unlimited,unlimitedSplits,inputs=TrafficStudy.Inputs(city.Traffic)});
            Assert.Equal((NetworkMode.Spillback,true),TurnSnapshot.DefaultHiring);
            var watch=Stopwatch.StartNew();
            long start=GC.GetAllocatedBytesForCurrentThread(),extra=0;
            double overhead=0;
            int k=0;
            CityGrowth? last=null;
            double error=0,closeSeconds=0;
            var trace=new ConvergenceTrace();
            EconomicMonitor.OnRound=(a,network,c,ages,exits,blocks,measurement,events)=>{
                double time=watch.Elapsed.TotalSeconds;
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                k++;
                error=0;
                double west=0,east=0,westCrossUnder=0,westHires=0,above=0,westUnserved=0,westUnder=0;
                for (int h=0;h<a.Parcels.Length;h++)
                {
                    bool fromWest=a.Parcels[h].X<divide;
                    if (fromWest)
                    {
                        westHires+=a.Limited.Assigned[h];
                        westUnserved+=a.Economy![h].Unmet+a.Economy[h].Unresolved;
                    }
                    foreach (var (j,w) in a.Limited.Workplaces[h])
                    {
                        double cost=network.Raw(h,j,previous:true);
                        if (stopping) error+=w*network.LegError(a,h,j);
                        if (cost>Commute.Budget) above+=w;
                        if (fromWest && cost<Commute.Budget) westUnder+=w;
                        if (fromWest && a.Parcels[j].X>=divide)
                        {
                            west+=w;
                            if (cost<Commute.Budget) westCrossUnder+=w;
                        }
                        if (!fromWest && a.Parcels[j].X<divide) east+=w;
                    }
                }
                DevelopmentPlan? growth=null;
                if (stopping || k%5==0)
                {
                    double before=watch.Elapsed.TotalSeconds;
                    growth=Project(s,a,ages,exits,events);
                    closeSeconds=watch.Elapsed.TotalSeconds-before;
                    if (stopping)
                    {
                        error/=measurement.Employed;
                        Save($"close-{k}",new {error,closeSeconds,pressureSettled=!a.Congestion!.Unsettled,
                            serviceExcess=a.Congestion.MaxServiceExcess,overlap=network.Discrepancy,
                            workerExits=exits.Sum(x=>x.People),blocks=blocks.Select((b,i)=>{
                                var change=growth.Changes[i];
                                var shop=a.Economy![i];
                                return new {a.Parcels[i].X,a.Parcels[i].Y,shop.ResidentPayTotal,shop.Customers,
                                    unserved=shop.Unmet+shop.Unresolved,change.In,change.Out,change.Arrivals,
                                    change.HomesBuilt,change.HomesRemoved,change.HomesSplit,change.Openings,
                                    closed=change.Business?.Closed.Total,change.JobsBuilt,change.HomesAtRisk};
                            })});
                    }
                    last=growth.Total;
                    Save($"blocks-{k}",blocks.Select((b,i)=>new { b.Workers,b.EmploymentRate,b.Occupied,b.LandValue,
                        a.Economy![i].Unmet,a.Economy[i].RetailFilled,a.Economy[i].OfficeFilled,
                        growth.Changes[i].EndResidents,growth.Changes[i].EndJobs,
                        risk=growth.Changes[i].Business?.Unsupported.Total,
                        officeMargin=growth.Changes[i].Business?.OfficeRent?.Margin,
                        retailMargin=growth.Changes[i].Business?.RetailRent?.Margin }));
                }
                var convergence=trace.Measure(a,network,c,divide,replay:!stopping && k>=26);
                Save($"round-{k}",new { k,seconds=time-overhead,bytes=bytes-start-extra,measurement,
                    convergence,c.DemandSeconds,c.ProfileSeconds,
                    belowReservation=a.Limited.BelowReservation?.Sum(),
                    unmatched=a.Limited.Unmatched.Sum(),unresolved=a.Limited.Residual.Sum(),
                    west,east,westCrossUnder,westHires,westUnder,westUnserved,above,
                    served=a.Economy!.Sum(b=>b.VisitsServed),unserved=a.Shops!.Unserved,
                    roadDenied=a.Economy!.Sum(b=>b.RoadDenied),labour=a.Economy!.Sum(b=>b.ResidentPayTotal),
                    c.Periods,c.Spillback,c.MaxServiceExcess,c.Outstanding,c.ResidualOffers,c.Deferred,
                    growth=growth?.Total });
                Assert.True(network.Coordinate);
                Assert.NotNull(a.Limited.BelowReservation);
                for (int h=0;h<a.Workforce.Length;h++)
                    Assert.InRange(a.Limited.BelowReservation[h],0,a.Limited.Unmatched[h]+1e-7);
                Assert.Equal(district ? 5e5 : 5e6,measurement.Employed+a.Limited.Vacant.Sum(),4);
                Assert.Equal(a.Workforce.Sum(),measurement.Employed+a.Limited.Unmatched.Sum()+a.Limited.Residual.Sum(),4);
                Assert.Equal(a.Shops!.Demand.Sum(),a.Shops.Unserved+a.Economy!.Sum(b=>b.Customers),4);
                Assert.InRange(c.MaxServiceExcess,0,1e-7);
                if (layout==Layout.Divided) Assert.Equal(0,west+east);
                overhead+=watch.Elapsed.TotalSeconds-time;
                extra+=GC.GetAllocatedBytesForCurrentThread()-bytes;
            };
            EmploymentFeedback turn;
            try
            {
                var snapshot=new TurnSnapshot(city,s.Library);
                turn=snapshot.Calculate(evolve:true);
                Assert.True(snapshot.Commit(s,turn));
            }
            finally { EconomicMonitor.OnRound=null; }
            watch.Stop();
            Save("final",new {hash,unlimited,unlimitedSplits,turn.Parameters,turn.Settled,turn.Review,turn.Rounds,
                total=watch.Elapsed.TotalSeconds,overhead,bytes=GC.GetAllocatedBytesForCurrentThread()-start-extra,
                peak=Process.GetCurrentProcess().PeakWorkingSet64,growth=turn.Growth!.Total });
            var g=turn.Growth.Total;
            double left=turn.Departures.Sum(x=>x.People)+g.Migration.RetireesLeft;
            Assert.Equal((district ? 1e6 : 1e7)+g.Vital.Net+g.Arrivals,
                city.Placements.Sum(x=>x.Stock!.Residents)+left,4);
            Assert.Equal(turn.Rounds.Length,k);
            Assert.True(turn.Parameters!.ShoppingFeedback && turn.Fractional && turn.NetworkMode==NetworkMode.Spillback);
            Assert.Equal(30,turn.Parameters.RoundLimit);
            Assert.Equal(turn.Review!.MeanSeconds!.Value,turn.Rounds[^1].Outcomes!.MeanSeconds!.Value,6);
            if (stopping) Assert.Equal(turn.Review.MeanAbsoluteError!.Value,error,6);
            if (stopping || k%5==0) Assert.Equal(JsonSerializer.Serialize(turn.Growth!.Total),JsonSerializer.Serialize(last));
        }

        [Fact]
        public void ReplayPreservesForecast()
        {
            var s=Start(7,1);
            Place(s,0,0,residents:10000,homes:4000);
            Place(s,1,0,shops:1200);
            Place(s,5,0,offices:5000);
            Place(s,6,0,shops:1600);
            Bridge(s,1,5,0,true);
            s.City.Reconcile(s.Library);
            var baseline=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            var trace=new ConvergenceTrace();
            int seen=0;
            EmploymentFeedback observed;
            try
            {
                EconomicMonitor.OnRound=(a,network,c,_,_,_,_,_)=>{
                    trace.Measure(a,network,c,3*Side,true);
                    seen++;
                };
                observed=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            }
            finally { EconomicMonitor.OnRound=null; }
            Assert.True(seen>1);
            Assert.Equal(baseline.Rounds.Length,seen);
            for (int i=0;i<seen;i++)
                Assert.Equal(baseline.Rounds[i] with { Seconds=0 },observed.Rounds[i] with { Seconds=0 });
            Assert.Equal(baseline.Review,observed.Review);
            Assert.Equal(baseline.Expectations.Delays,observed.Expectations.Delays);
            Assert.Equal(baseline.Expectations.Shopping,observed.Expectations.Shopping);
            Assert.Equal(JsonSerializer.Serialize(baseline.Growth!.Total),JsonSerializer.Serialize(observed.Growth!.Total));
        }

        [Fact]
        public void CommuteThreshold()
        {
            var counts=new ConvergenceTrace.Histogram();
            counts.Add(.25,5400);
            foreach(int seconds in new[]{60,300,600,900,1800,1801})
            {
                counts.Add(.5,5400-seconds);
                counts.Add(.75,5400+seconds);
            }
            Assert.Equal(.25,counts.Equal);
            Assert.Equal(7.75,counts.Total);
            Assert.All(counts.Below.Bands,w=>Assert.Equal(.5,w));
            Assert.All(counts.Above.Bands,w=>Assert.Equal(.75,w));
            Assert.Equal(WorkEligibility.Feasible,new Commute(1800,3600).Eligibility);
            var change=new ConvergenceTrace.Change();
            change.Add(.5,5400,5401);
            change.Add(2,5401,5400);
            change.Add(3,3600,7200);
            change.Add(4,5100,5400);
            Assert.Equal(2.5,change.BothWithinFive);
            Assert.Equal(3,change.EitherBeyondFifteen);
            Assert.Equal(5.5,change.Crossings);
            Assert.Equal(1.5,change.NetAbove);
            Assert.Throws<InvalidOperationException>(()=>counts.Add(1,double.PositiveInfinity));
        }

        private static SpillbackStudy RunCycle(BoulevardGraph graph)
        {
            var routes=new AccessRoutes(graph,default);
            var settings=new TrafficSettings();
            Array.Clear(settings.ToWork);
            settings.ToWork[^1]=1;
            static EdgeVolume Work(double n) => new() { WorkOut=n };
            var demand=new AccessRoutes.Demand([Work(1000),Work(990),Work(990),Work(10),Work(10)],
                [new(0,1,Work(990)),new(0,3,Work(10)),new(1,2,Work(990)),new(2,0,Work(990)),new(4,0,Work(10))],
                [0,2,3,4,4,5],0);
            var study=SpillbackStudy.Run(routes,demand,settings,true,default,
                Enumerable.Range(0,routes.Gates).Select(_=>new Pressure()).ToArray(),null);
            Assert.InRange(study.MaxStorageExcess,0,1e-7);
            Assert.InRange(study.MaxServiceExcess,0,1e-7);
            Assert.InRange(study.Rounding,0,1e-5);
            Assert.All(study.Journeys,j=>Assert.InRange(Math.Abs(j.Balance),0,1e-5));
            return study;
        }

        [Fact]
        public void SupplyCycle()
        {
            // Frozen aggregated turns around a triangle. Ten units want
            // to join and leave, only five can enter in the final bin.
            var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(0,1),(2,0),(-1,0)],
                [(0,1,1000,10,7200),(1,2,1000,10,7200),(2,0,1000,10,7200),
                 (1,3,1000,10,7200),(4,0,1000,10,30)],[(0,4),(1,3)],2,0,10);
            var study=RunCycle(graph);
            Assert.Equal(SimulationParameters.Solver.MaxSweeps,study.SupplySweeps);
            Assert.Equal(5,study.Journeys[0].Finished,7);
            Assert.Equal(5,study.Journeys[0].Queued,7);
        }

        [Fact]
        public void StorageCycle() => CheckStorageCycle();

        internal static void CheckStorageCycle()
        {
            // The ring admits ten external requests and can discharge seven.
            // Almost every proportional cut travels around the ring again.
            var graph=BoulevardGraph.FromDirected([(0,0),(1,0),(0,1),(2,0),(-1,0)],
                [(0,1,1,10,4200),(1,2,1,10,4158),(2,0,1,10,4158),
                 (1,3,1000,10,7200),(4,0,1000,10,7200)],[(0,4),(1,3)],2,0,10);
            var study=RunCycle(graph);
            Assert.Equal(1+SimulationParameters.Solver.MaxSweeps,study.StorageSweeps);
            Assert.Equal(7,study.Journeys[0].Finished,7);
            Assert.Equal(3,study.Journeys[0].Queued,7);
            Assert.Equal(3-study.Roads.Take(3).Sum(r=>r.Storage),study.Roads[4].PeakQueue,7);
        }

        [Fact]
        public void DefaultTurn()
        {
            var s=Start(3,1);
            Place(s,0,0,residents:1000,homes:400);
            Place(s,1,0,offices:500,shops:120);
            Place(s,2,0,homes:200,built:0);
            Assert.Equal((NetworkMode.Spillback,true),TurnSnapshot.DefaultHiring);
            var input=new TurnSnapshot(s.City,s.Library);
            var turn=input.Calculate(evolve:true);
            Assert.True(turn.Fractional && turn.Parameters!.ShoppingFeedback);
            Assert.Contains("-labour-v1",turn.Expectations.Network);
            Assert.Equal(NetworkMode.Spillback,turn.NetworkMode);
            Assert.Equal(30,EmploymentFeedback.RoundLimit(turn.Fractional,turn.NetworkMode));
            Assert.NotNull(turn.Growth);
            Assert.NotNull(turn.Rounds[^1].Outcomes);
            Assert.True(input.Commit(s,turn));
            Assert.True(s.City.LastTurn!.Fractional);
            Assert.Equal(NetworkMode.Spillback,s.City.LastTurn.NetworkMode);
            var next=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            Assert.True(next.Fractional && next.NetworkMode==NetworkMode.Spillback && next.Warm);
            const string sample="-sample-64-complete-v1";
            var live=s.City.Expectations!;
            const string districts="-district-bids-1500-300-v1";
            Assert.EndsWith(sample+districts,live.Network);
            Assert.Equal(1500,turn.Parameters.Values.GetProperty("Labour").GetProperty("DistrictTarget").GetInt32());
            Assert.Equal(300,turn.Parameters.Values.GetProperty("Labour").GetProperty("BidSpreadSeconds").GetInt32());
            s.City.Expectations=live with { Network=live.Network[..^districts.Length] };
            Assert.False(new TurnSnapshot(s.City,s.Library).Calculate(evolve:true).Warm);
            Assert.Equal(64,turn.Parameters.Values.GetProperty("Labour").GetProperty("ContractTarget").GetInt32());
            s.City.Expectations=live with { Network=live.Network[..^(sample.Length+districts.Length)] };
            Assert.False(new TurnSnapshot(s.City,s.Library).Calculate(evolve:true).Warm);
            s.City.Expectations=live;

            // Simulate older save metadata without running its solver.
            var old=s.City.LastTurn with { Fractional=false,Parameters=null };
            s.City.LastTurn=old;
            var saved=s.City.Expectations!;
            s.City.Expectations=saved with { Network=saved.Network.Replace("-fractional-v1","") };
            var forecast=new TurnSnapshot(s.City,s.Library).Calculate(evolve:true);
            Assert.True(forecast.Fractional && forecast.NetworkMode==NetworkMode.Spillback);
            Assert.False(forecast.Warm);
            Assert.Same(old,s.City.LastTurn);
        }

        [TrafficBenchmark]
        public void UnlimitedDistrictDecision() => TestHiringPolicy(unlimitedSplits:true);

        [TrafficBenchmark]
        public void HiringOnlyDistrictDecision() => TestHiringPolicy(unlimitedSplits:false);

        private static void TestHiringPolicy(bool unlimitedSplits)
        {
            Assert.Equal(Commute.Budget,Commute.HiringLimit);
            try
            {
                Commute.StudyUnlimitedHiring=true;
                Commute.StudyUnlimitedSplits=unlimitedSplits;
                Assert.Equal(unlimitedSplits,double.IsPositiveInfinity(Commute.RouteSplitLimit));
                Assert.Equal(WorkEligibility.Unreachable,new Commute(double.PositiveInfinity,0).HiringEligibility);
                Assert.Equal(WorkEligibility.Feasible,new Commute(3600,3600).HiringEligibility);
                Assert.Equal(WorkEligibility.OverBudget,new Commute(3600,3600).Eligibility);
                Measure(Layout.Connected,true);
                Measure(Layout.Divided,true);
            }
            finally { Commute.StudyUnlimitedHiring=Commute.StudyUnlimitedSplits=false; }
            Assert.Equal(Commute.Budget,Commute.HiringLimit);
        }

        // Measure startup and the first independently priced update on the
        // full layout. Cancel before the next update, never commit this probe.
        [TrafficBenchmark]
        public void MetropolitanStart()
        {
            var s=Metro(Layout.Connected);
            string hash=Hash(s);
            var inputs=TrafficStudy.Inputs(s.City.Traffic);
            using var stop=new CancellationTokenSource();
            long start=GC.GetAllocatedBytesForCurrentThread();
            var watch=Stopwatch.StartNew();
            EconomicMonitor.OnRound=(a,network,c,ages,exits,blocks,outcome,events)=>{
                watch.Stop();
                long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
                Assert.Equal(2000,a.Parcels.Length);
                Assert.True(network.Coordinate && network.Spillback);
                Assert.NotNull(a.Limited.BelowReservation);
                Assert.Equal(5e6,outcome.Employed+a.Limited.Vacant.Sum(),4);
                double unmatched=a.Limited.Unmatched.Sum(),residual=a.Limited.Residual.Sum();
                Assert.Equal(a.Workforce.Sum(),outcome.Employed+unmatched+residual,4);
                Assert.Equal(a.Shops!.Demand.Sum(),a.Shops.Unserved+a.Economy!.Sum(b=>b.Customers),4);
                Assert.InRange(c.MaxServiceExcess,0,1e-7);
                Directory.CreateDirectory(TrafficStudy.Folder);
                File.WriteAllText(Path.Combine(TrafficStudy.Folder,"metro-start.json"),
                    JsonSerializer.Serialize(new { hash,inputs,seconds=watch.Elapsed.TotalSeconds,bytes,
                        peak=Process.GetCurrentProcess().PeakWorkingSet64,outcome,unmatched,residual,
                        searching=a.Limited.BelowReservation.Sum(),a.Shops.Unserved,c.MaxServiceExcess,
                        c.Spillback,c.Periods,c.Outstanding,c.ResidualOffers,c.Deferred },Json));
                stop.Cancel();
            };
            try
            {
                var snapshot=new TurnSnapshot(s.City,s.Library);
                Assert.ThrowsAny<OperationCanceledException>(()=>snapshot.Calculate(token:stop.Token,evolve:true));
                Assert.True(stop.IsCancellationRequested);
                Assert.Equal(hash,Hash(s));
            }
            finally { EconomicMonitor.OnRound=null; }
        }

        [TrafficBenchmark]
        public void DistrictDecision()
        {
            Measure(Layout.Connected,true);
            Measure(Layout.Divided,true);
        }

        [TrafficBenchmark]
        public void MetropolitanStopping() => Measure(Layout.Connected,stopping:true);

        [TrafficBenchmark]
        public void DistrictStopping()
        {
            Measure(Layout.Connected,true,true);
            Measure(Layout.Divided,true,true);
            Measure(Layout.Connected,true,true,infill:true);
        }

        [TrafficBenchmark]
        public void BridgeDecision()
        {
            Measure(Layout.Connected);
            Measure(Layout.Divided);
        }
    }
}
