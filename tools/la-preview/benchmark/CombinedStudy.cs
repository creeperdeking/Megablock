using System.Security.Cryptography;

namespace Megablock;

// Isolated benchmark only. No turn history or game state is written.
internal static partial class CombinedStudy
{
    internal static string Input="";
    internal static bool Capture,Complete;
    internal static bool Verify => Mode=="--la-routing-verify";
    internal static bool Sections => Mode is "--la-routing-sections" or "--la-routing-sections-repeat" or "--la-routing-sections-review";
    internal static string Mode="";
    internal static bool Parse(ref string[] args,bool district,bool fingerprint)
    {
        var options=args.Where(x=>x.StartsWith("--la-routing-")).ToArray();
        if (options.Length==0) return false;
        Mode=options.Single();
        if (Mode is "--la-routing-market-opening" or "--la-routing-market-review")
        {
            if (district || fingerprint || args.Any(x=>x.StartsWith("--") && x!=Mode) || MacroGrid.Enabled)
                throw new ArgumentException("Expected a standalone LA market comparison.");
            args=args.Where(x=>x!=Mode).ToArray();
            Capture=Mode=="--la-routing-market-opening";
            if (Capture) MacroGrid.Configure(8,FractionalHiring.SpillbackLimit,170000);
            Console.WriteLine($"GP-187 {Mode} with the ordinary 384-sweep handoff.");
            return true;
        }
        if (Sections)
        {
            if (fingerprint || args.Any(x=>x.StartsWith("--") && x!=Mode && x is not ("--suburban" or "--district")))
                throw new ArgumentException("Expected --preview and one GP-184 stage.");
            AreaWork.SupplyAt=128;
            AreaWork.LocalReset=true;
        }
        else if (Verify)
        {
            if (!district || !fingerprint || args.Any(x=>x.StartsWith("--") && x!=Mode && x is not ("--suburban" or "--district")))
                throw new ArgumentException("Verify checkpoints on a district with --preview --fingerprint.");
            TransferStudy.Use=DetourStudy.JointResponse=true;
        }
        else if (district || fingerprint || args.Any(x=>x.StartsWith("--") && x!=Mode) ||
                 Mode is not ("--la-routing-opening" or "--la-routing-prices" or "--la-routing-sample" or "--la-routing-areas" or "--la-routing-freeze" or "--la-routing-supply-review"))
            throw new ArgumentException("Choose one LA routing stage and --preview.");
        Capture=Verify || Mode=="--la-routing-opening";
        args=args.Where(x=>x!=Mode).ToArray();
        Console.WriteLine(Mode=="--la-routing-areas" ? "GP-181 transport partitions on GP-180 work prices." :
            $"GP-180 {Mode} on the live developing turn.");
        return true;
    }

    internal static void StudyAreas(BoulevardGraph graph,TrafficParcel[] parcels,TrafficSettings settings,CancellationToken token)
    {
        if (Mode!="--la-routing-areas") return;
        using var reader=Read("prices");
        int count=reader.ReadInt32();
        if (count!=3*graph.Links.Length) throw new InvalidDataException("Unexpected gate count.");
        var prices=new GateDelay[count];
        for (int i=0;i<count;i++) prices[i]=new(reader.ReadDouble(),reader.ReadDouble());
        End(reader);
        int searches=parcels.Count(p=>p.Workers(settings.EmployedResidentPercent/100)>0)+parcels.Count(p=>p.Jobs>0);
        Console.WriteLine($"GP-181 opening roots {searches}, directed links {graph.Links.Length}.");
        var study=new QuadtreeStudy(graph,prices,token);
        var selected=new TransferAreas(graph,searches,token);
        foreach (int blocks in new[]{2,4,8,16,0,-1})
        {
            string label=blocks switch { -1=>"refined",0=>"GP-177",_=>blocks.ToString() };
            Func<int,int>? side=blocks switch { -1=>null,0=>selected.SideAt,_=>_=>blocks*SimConstants.BlockCells };
            foreach (var row in study.Measure(side,token))
                Console.WriteLine($"GP-181 {label} {row}");
        }
        Stop();
    }

    internal static void NetworkReady(WorkNetwork network,CancellationToken token)
    {
        if (Mode=="--la-routing-market-opening") MarketNetwork=network;
        if (Mode=="--la-routing-market-review")
        {
            network.OpeningPrices(token);
            Stop();
        }
        if (Mode.Length!=0 && !Capture) Run(network,token);
    }

    internal static BinaryReader Read(string kind)
    {
        var path=FileName(kind);
        using (var stream=File.OpenRead(path))
            Console.WriteLine($"GP-180 reading {kind} SHA256 {Convert.ToHexString(SHA256.HashData(stream))}");
        var reader=new BinaryReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20));
        if (reader.ReadString()=="GP-180-v1 "+kind+" "+Input) return reader;
        reader.Dispose();
        throw new InvalidDataException("Opening data do not match this city and library.");
    }

    internal static void End(BinaryReader reader)
    {
        if (reader.ReadString()!="complete" || reader.BaseStream.Position!=reader.BaseStream.Length)
            throw new InvalidDataException("Incomplete routing input.");
    }

    private static void Run(WorkNetwork network,CancellationToken token)
    {
        if (Sections || Mode is "--la-routing-prices" or "--la-routing-freeze" or "--la-routing-supply-review") network.OpeningPrices(token);
        else network.CompareRouting(token);
        Stop();
    }
    internal static string FileName(string kind) => $"tools/la-preview/out/gp180-{kind}-{Input.Split(' ')[1][..12]}.bin";
    internal static void Stop()
    {
        Complete=true;
        throw new Probe.DiagnosticStop();
    }

    internal static void Write(string kind,Action<BinaryWriter> payload,CancellationToken token)
    {
        var path=FileName(kind);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,1<<20))
        using (var writer=new BinaryWriter(file))
        {
            writer.Write("GP-180-v1 "+kind+" "+Input);
            payload(writer);
            token.ThrowIfCancellationRequested();
            writer.Write("complete");
        }
        using (var stream=File.OpenRead(temp))
            Console.WriteLine($"GP-180 {kind} {stream.Length} bytes SHA256 {Convert.ToHexString(SHA256.HashData(stream))}");
        File.Move(temp,path,true);
    }

    internal static void Save(WorkAccess current,CancellationToken token)
    {
        if (current.Shops==null || !current.ShoppingFeedback || !current.BusinessDynamics)
            throw new InvalidOperationException("Expected live shopping with retail staffing.");
        var shops=current.Shops;
        var work=current.Limited;
        Console.WriteLine($"GP-180 opening assigned {work.Assigned.Sum():R}, unmatched {work.Unmatched.Sum():R}, unresolved {work.Residual.Sum():R}, served {shops.Customers.Sum():R}, unmet {shops.Unserved:R}, denied {shops.RoadDenied?.Sum():R}.");
        if (Mode=="--la-routing-market-opening")
        {
            MarketNetwork!.SaveMarketPrices(current,token);
            Stop();
        }
        Write("opening",writer=>
        {
            writer.Write(current.Parcels.Length);
            writer.Write(current.Network.Links.Length);
            void Rows((int Site,double Amount)[][] rows)
            {
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(row.Length);
                    foreach (var (site,amount) in row)
                    {
                        writer.Write(site);
                        writer.Write(amount);
                    }
                }
            }
            Rows(work.Workplaces);
            Rows(shops.RoadTrips??shops.ByOrigin);
            foreach (double value in shops.Unmet) writer.Write(value);
            foreach (double value in shops.Residual) writer.Write(value);
        },token);
        if (!Verify) Stop();
    }
}

internal sealed partial class WorkNetwork
{
    private readonly record struct SampleLeg(double Direct,double Detour,double Share,double Response)
    {
        internal double Time(bool split) => Direct+(Detour-Direct)*(split ? Share : Detour<Direct ? 1 : 0);
    }

    // Measure real Direction.Times calls on the original graph and all
    // active origins. The two peaks sample roots independently. Only the
    // intersection has both prices available for a daily check.
    internal void CompareRouting(CancellationToken token)
    {
        using var reader=CombinedStudy.Read("prices");
        if (reader.ReadInt32()!=_routes.Gates || !Coordinate || !_reroute)
            throw new InvalidDataException("Expected live adaptive work pricing.");
        var raw=new GateDelay[_routes.Gates];
        for (int i=0;i<raw.Length;i++)
        {
            double a=reader.ReadDouble(),b=reader.ReadDouble();
            if (!double.IsFinite(a+b) || a<0 || b<0) throw new InvalidDataException("Invalid gate price.");
            raw[i]=new(a,b);
        }
        CombinedStudy.End(reader);
        double weight=FeedbackMethod.Live.Weight(null,false);
        var expected=raw.Select(r=>r*weight).ToArray();
        Console.WriteLine($"GP-180 nonzero gates {raw.Count(r=>r.Out+r.Back>0)}, cold weight {weight}.");
        const int size=192;
        int[] Select(int[] active) => active.Length<=size ? active :
            Enumerable.Range(0,size).Select(i=>active[(2*i+1)*active.Length/(2*size)]).ToArray();
        int[] homes=Select(_homes),jobs=Select(_jobs);
        int n=_free.Parcels.Length;
        var am=new (double Full,double Matrix)[homes.Length,jobs.Length];
        var first=new SampleLeg[2,homes.Length,jobs.Length];
        var check=new WorkTree.TransferCheck(_routes);
        int feasible=0,priced=0,changed=0,finite=0;
        double worstDay=0,totalGap=0;
        var target=TravelTable.Create(n);
        foreach (bool back in new[]{false,true})
        {
            var source=back ? _back : _out;
            var roots=back ? homes : jobs;
            var opposite=back ? jobs : homes;
            var free=back ? _free.Homeward : _free.Outward;
            var costs=source.TransferPrices(raw);
            var direct=new WorkTree?[n];
            foreach (int d in roots) direct[d]=source.PrimaryTree(d);
            var sample=new WorkDirection(_routes,back ? homes : _homes,back ? _jobs : jobs,back,token,
                _free.Parcels,direct,false);
            var full=new WorkTree[n];
            var matrix=new WorkTree[n];
            Console.WriteLine($"GP-180 return={back}, roots {roots.Length}, active origins {(back?_jobs:_homes).Length}.");
            for (int repeat=0;repeat<2;repeat++)
            {
                var compiler=new DirectionalTransfers(_routes,costs,token);
                var a=TravelTable.Large(n) ? new WorkTree.Storage() : null;
                var b=a==null ? null : new WorkTree.Storage();
                for (int k=0;k<roots.Length;k++)
                {
                    int d=roots[k];
                    for (int i=0;i<2;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        bool use=((k+i+repeat+(back ? 1 : 0))&1)!=0;
                        using var timing=SimulationProfile.Stage(use ? "fixed transfer search" : "detailed search");
                        if (use) matrix[d]=compiler.Search(d,token,b);
                        else full[d]=WorkTree.Detour(_routes,d,costs,token,a);
                    }
                }
            }
            long reachable=0,diverged=0;
            double worst=0;
            using (SimulationProfile.Stage("paired price audit"))
            for (int k=0;k<roots.Length;k++)
            {
                token.ThrowIfCancellationRequested();
                int d=roots[k];
                check.Compare(full[d],matrix[d],costs);
                for (int o=0;o<n;o++)
                {
                    double min=back ? free[d][o] : free[o][d];
                    var (a,b,different)=check.Read(full[d],matrix[d],o,d,min);
                    if (!double.IsFinite(min)) continue;
                    reachable++;
                    if (different) diverged++;
                    worst=Math.Max(worst,Math.Abs(a-b));
                }
                for (int p=0;p<opposite.Length;p++)
                {
                    int o=opposite[p],h=back ? d : o,j=back ? o : d;
                    double min=free[h][j];
                    var (a,b,_)=check.Read(full[d],matrix[d],o,d,min);
                    var park=BlockParking.Costs(_free.Parcels[h].Parking,_free.Parcels[j].Parking);
                    double Price(double t)=>Math.Max(min,t+(back ? park.Back : park.Out));
                    if (!back) am[p,k]=(Price(a),Price(b));
                    else
                    {
                        var morning=am[k,p];
                        var status=new Commute(morning.Full,Price(a)).Eligibility;
                        if (status==WorkEligibility.Feasible) feasible++;
                        if (status!=new Commute(morning.Matrix,Price(b)).Eligibility)
                            throw new InvalidDataException("Changed raw budget status.");
                    }
                }
            }
            Console.WriteLine($"GP-180 reachable legs {reachable}, different paths {diverged}, maximum raw price gap {worst:R} s.");

            var result=new SampleLeg[2,roots.Length,opposite.Length];
            var hashes=new string?[2];
            // Warm both implementations on the same buffers. Rotate all
            // four timed cases through all four positions.
            for (int repeat=-1;repeat<4;repeat++)
            for (int pos=0;pos<4;pos++)
            {
                int mode=(repeat+pos+4+(back ? 2 : 0))%4;
                int type=mode/2;
                bool joint=(mode&1)!=0;
                sample.ResetTrial(type==0 ? full : matrix,token);
                using (SimulationProfile.Stage(repeat<0 ? "update warmup" : "update "+mode))
                {
                    sample.SetResponse(raw,expected);
                    sample.Times(expected,free,target,true,token,true,joint:joint);
                }
                using var audit=SimulationProfile.Stage("joint output audit");
                var hash=sample.TrialDigest(target,token);
                hashes[type]??=hash;
                if (hash!=hashes[type]) throw new InvalidDataException("Joint update changed route state.");
                if (repeat!=0 || joint) continue;
                for (int k=0;k<roots.Length;k++)
                for (int p=0;p<opposite.Length;p++)
                {
                    int h=back ? roots[k] : opposite[p], j=back ? opposite[p] : roots[k];
                    var leg=sample.Get(h,j);
                    result[type,k,p]=new(leg.Direct,leg.Detour,leg.Share,leg.Response);
                }
            }
            Console.WriteLine($"GP-180 identical separate/joint state SHA256 detailed {hashes[0]}, fixed {hashes[1]}.");
            for (int k=0;k<roots.Length;k++)
            for (int p=0;p<opposite.Length;p++)
            {
                if (!back)
                {
                    for (int t=0;t<2;t++) first[t,p,k]=result[t,k,p];
                    continue;
                }
                if (!double.IsFinite(_free.Outward[homes[k]][jobs[p]]+free[homes[k]][jobs[p]])) continue;
                Commute Day(int t)
                {
                    var x=first[t,k,p];
                    var y=result[t,k,p];
                    bool split=Math.Max(x.Direct,x.Detour)+Math.Max(y.Direct,y.Detour)<=Commute.RouteSplitLimit;
                    return new(x.Time(split),y.Time(split));
                }
                var before=Day(0);
                var after=Day(1);
                finite++;
                if (before.Eligibility==WorkEligibility.Feasible) priced++;
                if (before.Eligibility!=after.Eligibility) changed++;
                double gap=Math.Abs(before.Total-after.Total);
                worstDay=Math.Max(worstDay,gap);
                totalGap+=gap;
            }
        }
        Console.WriteLine($"GP-180 days {am.Length}, raw feasible {feasible}, raw eligibility changes 0. Smoothed finite {finite}, detailed feasible {priced}, eligibility changes {changed}, max daily gap {worstDay:R}, mean absolute gap {totalGap/finite:R} s.");
    }

    // At the cold opening every work trip is on a direct path. Rebuild
    // the same graph, use the admitted shopping rows in their original
    // order, and run the live aggregate, corridor audit and spillback code.
    internal void OpeningPrices(CancellationToken token,GateDelay[]? live=null)
    {
        if (!Coordinate || !Spillback || _initialized || _corridors==null)
            throw new InvalidOperationException("Expected a fresh developing turn.");
        using var stage=SimulationProfile.Stage("restore opening inputs");
        using var reader=CombinedStudy.Read("opening");
        int n=_free.Parcels.Length;
        if (reader.ReadInt32()!=n || reader.ReadInt32()!=_routes.Links)
            throw new InvalidDataException("Rebuild the opening data after a network edit.");
        (int,double)[][] Rows()
        {
            var rows=new (int,double)[n][];
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                int count=reader.ReadInt32();
                if ((uint)count>n) throw new InvalidDataException("Invalid demand row size.");
                var row=rows[h]=new (int,double)[count];
                for (int k=0;k<count;k++)
                {
                    int j=reader.ReadInt32();
                    double v=reader.ReadDouble();
                    if ((uint)j>=n || !double.IsFinite(v) || v<0) throw new InvalidDataException("Invalid demand.");
                    row[k]=(j,v);
                }
            }
            return rows;
        }
        var matches=_free.Limited with { Workplaces=Rows() };
        if (CombinedStudy.Mode=="--la-routing-market-review")
        {
            CompareMarkets(matches.Workplaces,token);
            return;
        }
        var road=Rows();
        double[] Vector() => Enumerable.Range(0,n).Select(_=>reader.ReadDouble()).ToArray();
        // Aggregate reads only admitted road trips and unserved visits.
        // These are routing inputs, never a reconstructed sales report.
        var shop=new RetailPlan([],[],[],[],Vector(),Vector()) { RoadTrips=road };
        CombinedStudy.End(reader);
        if (CombinedStudy.Mode is "--la-routing-supply-review" or "--la-routing-sections-review")
        {
            stage.Next("review supply prices");
            CompareSupply(matches.Workplaces,road,token);
            return;
        }
        if (live==null) Probe.Mark("round setup");
        stage.Next("reprice opening demand");
        if (CombinedStudy.Sections)
        {
            MeasureSections(matches,shop,token);
            return;
        }
        if (CombinedStudy.Mode=="--la-routing-freeze")
        {
            var demand=_routes.Aggregate(_free,_free.Settings,token,matches,shop,this);
            Verify(demand.Desired);
            AreaWork.Freeze(_routes.Graph,_free.Settings,demand,token);
            return;
        }
        var pressure=CongestionEstimate.Price(_free,_routes,matches,token,shop,this);
        if (live==null) Probe.Mark("finish pricing");
        else
        {
            if (!pressure.Resources.Select(r=>r.Delay).SequenceEqual(live))
                throw new InvalidDataException("Replayed prices differ from the live turn.");
            Console.WriteLine($"GP-180 replay matched all {live.Length} directional price pairs.");
        }
        Console.WriteLine($"GP-180 spillback {pressure.Spillback}, pending {pressure.Outstanding:R}, deferred {pressure.Deferred:R}, residual {pressure.ResidualOffers:R}, unmet {pressure.UnmetShopping:R}, load seconds {pressure.DemandSeconds:R}, profile seconds {pressure.ProfileSeconds:R}.");
        CombinedStudy.Write("prices",w=>
        {
            w.Write(pressure.Resources.Length);
            foreach (var r in pressure.Resources)
            {
                w.Write(r.Delay.Out);
                w.Write(r.Delay.Back);
            }
        },token);
    }

    internal void VerifyOpening(GateDelay[] raw,CancellationToken token)
    {
        var copy=new WorkNetwork(_free,_routes,NetworkMode.Spillback,token,false) { Coordinate=true };
        copy.CreateCorridors();
        copy.OpeningPrices(token,raw);
        copy.CompareRouting(token);
    }
}

internal sealed partial class WorkDirection
{
    internal WorkTree PrimaryTree(int d) => _rows[d].Direct;

    internal void ResetTrial(WorkTree[] alternate,CancellationToken token)
    {
        if (_response!=null) Array.Clear(_response);
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            row.Other=alternate[d];
            foreach (int i in row.Columns)
            {
                var v=row[i];
                v.Direct=v.Detour=v.Share=v.Response=v.Ratio=0;
            }
        }
    }

    internal string TrialDigest(TravelTable target,CancellationToken token)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var data=new double[6*_origins.Length];
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            int next=0;
            var row=_rows[d];
            foreach (int i in row.Columns)
            {
                int o=_origins[i];
                var v=row[i];
                data[next++]=v.Direct;
                data[next++]=v.Detour;
                data[next++]=v.Response;
                data[next++]=v.Share;
                data[next++]=v.Ratio;
                data[next++]=_back ? target[d][o] : target[o][d];
            }
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan(0,next)));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
