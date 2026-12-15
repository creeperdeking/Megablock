namespace Megablock;

// Hold the GP-180 cold assignment and route choices fixed. Use the same
// door-to-door readers as the live independent commute and shopping reviews.
internal sealed partial class WorkNetwork
{
    private sealed record SupplyPrices(int Limit,GateDelay[] Work,GateDelay[] Shops,bool[] Blocked)
    {
        internal static SupplyPrices Read(int limit,string key,int count)
        {
            using var r=CombinedStudy.Read(CombinedStudy.Sections ? $"section-{limit}" : $"supply-{limit}");
            if (r.ReadString()!=key || r.ReadInt32()!=count)
                throw new InvalidDataException("Stale GP-183 price checkpoint.");
            GateDelay Delay()
            {
                var price=new GateDelay(r.ReadDouble(),r.ReadDouble());
                if (!double.IsFinite(price.Out+price.Back) || price.Out<0 || price.Back<0)
                    throw new InvalidDataException("Invalid gate price.");
                return price;
            }
            var result=new SupplyPrices(limit,new GateDelay[count],new GateDelay[count],new bool[count]);
            for (int i=0;i<count;i++)
            {
                result.Work[i]=Delay();
                result.Shops[i]=Delay();
                result.Blocked[i]=r.ReadBoolean();
            }
            CombinedStudy.End(r);
            return result;
        }

        internal void CompareGates(SupplyPrices control)
        {
            void Gates(string label,GateDelay[] original,GateDelay[] trial)
            {
                long changed=0,above=0;
                double gap=0,largest=0;
                void Leg(double delta)
                {
                    if (delta==0) return;
                    changed++;
                    if (delta>1) above++;
                    largest=Math.Max(largest,delta);
                    gap+=delta;
                }
                for (int i=0;i<original.Length;i++)
                {
                    Leg(Math.Abs(original[i].Out-trial[i].Out));
                    Leg(Math.Abs(original[i].Back-trial[i].Back));
                }
                Console.WriteLine($"GP-183 {Limit} gates {label} changed {changed}/{2*original.Length} above1 {above} meanAbs {gap/(2*original.Length):R} max {largest:R}");
            }
            Gates("work",control.Work,Work);
            Gates("shopping",control.Shops,Shops);
            int different=Blocked.Where((b,i)=>b!=control.Blocked[i]).Count();
            Console.WriteLine($"GP-183 {Limit} blocked {Blocked.Count(b=>b)} control {control.Blocked.Count(b=>b)} changes {different}");
        }
    }

    private sealed class JourneyGaps(bool work,bool opportunities=false,int count=0,int sites=0)
    {
        private readonly double[]? _gaps=CombinedStudy.Sections ? new double[count] : null;
        private readonly double[]? _weights=CombinedStudy.Sections && !opportunities ? new double[count] : null;
        private readonly double[] _homes=new double[sites],_jobs=new double[sites];
        private int _size;
        private readonly HashSet<int> _homesChanged=new(),_sitesChanged=new();
        private long _rows,_different,_missing;
        private double _weight,_out,_back,_base,_trial,_absolute,_max,_above1,_above60;
        private double _within,_near,_lost,_gained;
        internal void Record(int h,int j,Commute a,Commute b,double w,double minOut,double minBack)
        {
            _rows++;
            if (a.Eligibility==WorkEligibility.Unreachable && b.Eligibility==a.Eligibility)
            {
                if (!opportunities) throw new InvalidDataException("Assigned trip is unreachable.");
                if (double.IsFinite(minOut+minBack))
                    throw new InvalidDataException("Lost reachable opportunity.");
                _missing++;
                return;
            }
            if (!double.IsFinite(a.Total+b.Total) || Math.Min(a.Out,b.Out)<minOut || Math.Min(a.Back,b.Back)<minBack)
                throw new InvalidDataException("Nonfinite or below-minimum journey.");
            double delta=Math.Abs(a.Total-b.Total);
            if (_gaps!=null)
            {
                _gaps[_size]=delta;
                if (_weights!=null) _weights[_size]=w;
                _size++;
                _homes[h]+=w*delta;
                _jobs[j]+=w*delta;
                if (work && a.Eligibility!=b.Eligibility)
                    Console.WriteLine($"GP-184 crossing {(opportunities?"pair":"workers")} {h} {j} {w:R} {a.Total:R} {b.Total:R}");
            }
            _weight+=w;
            _out+=w*Math.Abs(a.Out-b.Out);
            _back+=w*Math.Abs(a.Back-b.Back);
            _base+=w*a.Total;
            _trial+=w*b.Total;
            _absolute+=w*delta;
            _max=Math.Max(_max,delta);
            if (a!=b) _different++;
            if (delta>1) _above1+=w;
            if (delta>60) _above60+=w;
            if (!work) return;
            if (Math.Abs(a.Total-Commute.Budget)<=300) _near+=w;
            if (a.Total<=Commute.Budget) _within+=w;
            if (a.Eligibility==b.Eligibility) return;
            if (a.Total<=Commute.Budget) _lost+=w;
            else _gained+=w;
            _homesChanged.Add(h);
            _sitesChanged.Add(j);
        }

        internal void Report(int limit,string purpose)
        {
            if (_weight<=0) throw new InvalidDataException("Missing GP-183 journey sample.");
            if (_gaps!=null)
            {
                Array.Sort(_gaps,_weights,0,_size);
                double Quantile(double fraction)
                {
                    if (_weights==null) return _gaps[(int)Math.Ceiling(fraction*_size)-1];
                    double sum=0;
                    for (int i=0;i<_size;i++)
                        if ((sum+=_weights[i])>=fraction*_weight) return _gaps[i];
                    throw new InvalidDataException("Incomplete weighted sample.");
                }
                Console.WriteLine($"GP-184 {purpose} median {Quantile(.5):R} p95 {Quantile(.95):R} largest total by home {Array.IndexOf(_homes,_homes.Max())} {_homes.Max():R} site {Array.IndexOf(_jobs,_jobs.Max())} {_jobs.Max():R}");
            }
            Console.WriteLine($"GP-183 {limit} {purpose} rows {_rows} missing {_missing} changed {_different} weight {_weight:R} mean {_base/_weight:R} trial {_trial/_weight:R} outAbs {_out/_weight:R} backAbs {_back/_weight:R} dayAbs {_absolute/_weight:R} max {_max:R} above1 {_above1:R} above60 {_above60:R}");
            if (work) Console.WriteLine($"GP-183 {limit} {purpose} eligible {_within:R} near300 {_near:R} lost {_lost:R} gained {_gained:R} homes {_homesChanged.Count} sites {_sitesChanged.Count}");
        }
    }

    private void CompareSupply((int,double)[][] workers,(int,double)[][] shopping,CancellationToken token)
    {
        string key=AreaWork.Key(_routes.Graph,_free.Settings);
        SupplyPrices Load(int limit)=>SupplyPrices.Read(limit,key,_routes.Gates);
        var control=Load(CombinedStudy.Sections ? 0 : 384);
        var trials=CombinedStudy.Sections ? new[]{Load(1)} : new[]{Load(128),Load(64)};
        foreach (var t in trials) t.CompareGates(control);
        if (_pairs!=null) throw new InvalidOperationException("Expected full active work rectangle.");
        var minA=_free.Outward.RowReader();
        var minB=_free.Homeward.RowReader();
        void Work()
        {
            var baseline=ReviewPrices(control.Work,token);
            foreach (var t in trials)
            {
                var trial=ReviewPrices(t.Work,token);
                int sites=_free.Parcels.Length;
                var opportunities=new JourneyGaps(true,true,_homes.Length*_jobs.Length,sites);
                var assigned=new JourneyGaps(true,false,workers.Sum(r=>r.Length),sites);
                var weight=new double[_free.Parcels.Length];
                int visited=0;
                foreach (int h in _homes)
                {
                    token.ThrowIfCancellationRequested();
                    var am=minA(h);
                    var pm=minB(h);
                    Array.Clear(weight);
                    foreach (var (j,w) in workers[h]) weight[j]+=w;
                    foreach (int j in _jobs)
                    {
                        var a=baseline(h,j);
                        var b=trial(h,j);
                        if (weight[j]>0)
                        {
                            assigned.Record(h,j,a,b,weight[j],am[j],pm[j]);
                            visited++;
                        }
                        opportunities.Record(h,j,a,b,1,am[j],pm[j]);
                    }
                }
                if (visited!=workers.Sum(row=>row.Count(x=>x.Item2>0)))
                    throw new InvalidDataException("Assigned work pair outside review or duplicated.");
                opportunities.Report(t.Limit,"opportunities");
                assigned.Report(t.Limit,"workers");
            }
        }
        Work();
        var original=_routes.Costs(_free,control.Shops,token,shopping:true);
        foreach (var t in trials)
        {
            var prices=t.Shops.AsSpan().SequenceEqual(control.Shops)
                ? original : _routes.Costs(_free,t.Shops,token,shopping:true);
            var visits=new JourneyGaps(false,false,shopping.Sum(r=>r.Length),shopping.Length);
            for (int h=0;h<shopping.Length;h++)
            {
                token.ThrowIfCancellationRequested();
                var am=minA(h);
                var pm=minB(h);
                foreach (var (j,w) in shopping[h])
                    if (w>0) visits.Record(h,j,new(original.Out[h][j],original.Back[h][j]),
                        new(prices.Out[h][j],prices.Back[h][j]),w,am[j],pm[j]);
            }
            visits.Report(t.Limit,"admittedShopping");
        }
    }
}
