namespace Megablock;

internal static class TransferStudy
{
    internal static bool Opening,Feedback,Use,Merge;

    internal static void Compare(EmploymentFeedback control,EmploymentFeedback pilot)
    {
        var a=control.Plan;
        var b=pilot.Plan;
        if (!a.Parcels.Select(p=>(p.X,p.Y,p.Width,p.Height)).SequenceEqual(
            b.Parcels.Select(p=>(p.X,p.Y,p.Width,p.Height)))) throw new InvalidDataException("District changed.");
        long lost=0,added=0,crossings=0;
        double massLost=0,massAdded=0,total=0,max=0,outward=0,homeward=0,shops=0,weighted=0;
        static double Gap(double x,double y) => x.Equals(y) ? 0 :
            double.IsFinite(x) && double.IsFinite(y) ? Math.Abs(x-y) : double.PositiveInfinity;
        int n=a.Parcels.Length;
        var old=new double[n];
        var current=new double[n];
        for (int h=0;h<n;h++)
        {
            Array.Clear(old);
            Array.Clear(current);
            foreach (var (j,w) in a.Limited.Workplaces[h]) old[j]+=w;
            foreach (var (j,w) in b.Limited.Workplaces[h]) current[j]+=w;
            for (int j=0;j<n;j++)
            {
                if (old[j]>0 && current[j]==0) { lost++; massLost+=old[j]; }
                if (current[j]>0 && old[j]==0) { added++; massAdded+=current[j]; }
                double gap=Math.Abs(old[j]-current[j]);
                max=Math.Max(max,gap);
                total+=gap;
                var x=a.Cost(h,j);
                var y=b.Cost(h,j);
                if (x.Eligibility!=y.Eligibility) crossings++;
                double am=Gap(x.Out,y.Out),pm=Gap(x.Back,y.Back);
                if (old[j]>0) weighted+=old[j]*(am+pm);
                outward=Math.Max(outward,am);
                homeward=Math.Max(homeward,pm);
                shops=Math.Max(shops,Gap(a.ShopTime(h,j),b.ShopTime(h,j)));
            }
        }
        Console.WriteLine($"Transfer comparison dropped {lost} ({massLost:R} workers), added {added} ({massAdded:R} workers), absolute worker difference sum {total:R}, maximum {max:R}.");
        Console.WriteLine($"Transfer comparison across {n*n} pairs, changed eligibility {crossings}, max gaps out {outward:R}, back {homeward:R}, shopping {shops:R} s, baseline worker-weighted absolute leg sum {weighted/a.Limited.Assigned.Sum():R} s.");
    }
}

internal sealed partial class WorkDirection
{
    internal double[] TransferPrices(GateDelay[] raw) => Values(raw);
}

internal sealed partial class WorkNetwork
{
    partial void AuditTransfers(GateDelay[] raw,CancellationToken token)
    {
        if (CombinedStudy.Verify) VerifyOpening(raw,token);
        if (!TransferStudy.Feedback) return;
        int repeats=TransferStudy.Merge ? 3 : 1;
        for (int repeat=0;repeat<repeats;repeat++) SampleTransfers(raw,token,repeat);
    }

    // Sample all district roots and a stratified subset on the full map.
    // Compare every origin at each chosen destination. Check complete days
    // at the intersection of the independently sampled morning/evening roots.
    internal void SampleTransfers(GateDelay[]? raw,CancellationToken token,int repeat=0)
    {
        using var sample=SimulationProfile.Stage("paired transfer study");
        int[] Select(int[] sites) => sites.Length<=320 ? sites : Enumerable.Range(0,96)
            .Select(k=>sites[(2*k+1)*sites.Length/192]).ToArray();
        int[] homes=Select(_homes),jobs=Select(_jobs);
        var days=new (double Full,double Matrix)[homes.Length,jobs.Length];
        var sites=_free.Parcels;
        var audit=new WorkTree.TransferCheck(_routes);
        var areas=TransferStudy.Merge ? new TransferAreas(_routes.Graph,_homes.Length+_jobs.Length,token) : null;
        raw??=new GateDelay[_routes.Gates];
        long eligible=0,changed=0;
        foreach (bool back in new[]{false,true})
        {
            double[] costs=(back ? _back : _out).TransferPrices(raw);
            int[] roots=back ? homes : jobs,opposite=back ? jobs : homes;
            var matrix=new DirectionalTransfers(_routes,costs,token);
            var merged=areas==null ? null : new DirectionalTransfers(_routes,costs,token,areas:areas);
            WorkTree.Storage? left=TravelTable.Large(sites.Length) ? new() : null;
            WorkTree.Storage? right=left==null ? null : new();
            WorkTree.Storage? parent=merged!=null && left!=null ? new() : null;
            long paths=0,different=0,trees=0;
            double worst=0;
            for (int k=0;k<roots.Length;k++)
            {
                token.ThrowIfCancellationRequested();
                int d=roots[k];
                WorkTree Search(int method)
                {
                    using var timing=SimulationProfile.Stage(method switch {
                        0=>"transfer control search",1=>"transfer query and expansion",_=>"merged query and expansion" });
                    return method switch {
                        0=>WorkTree.Detour(_routes,d,costs,token,left),
                        1=>matrix.Search(d,token,right),
                        _=>merged!.Search(d,token,parent) };
                }
                // Rotate which method sees the warmer caches at each root.
                int methods=merged==null ? 2 : 3;
                var treesAtRoot=new WorkTree[methods];
                for (int i=0;i<methods;i++)
                {
                    int method=(k+i+repeat+(back ? 1 : 0))%methods;
                    treesAtRoot[method]=Search(method);
                }
                var full=treesAtRoot[0];
                var compiled=treesAtRoot[^1];
                using var check=SimulationProfile.Stage("transfer path audit");
                if (merged!=null)
                {
                    audit.Compare(full,treesAtRoot[1],costs);
                    for (int o=0;o<sites.Length;o++)
                        audit.Read(full,treesAtRoot[1],o,d,back ? _free.Homeward[d][o] : _free.Outward[o][d]);
                }
                audit.Compare(full,compiled,costs);
                long before=different;
                for (int o=0;o<sites.Length;o++)
                {
                    int h=back ? d : o,j=back ? o : d;
                    double min=back ? _free.Homeward[h][j] : _free.Outward[h][j];
                    var (a,b,diverged)=audit.Read(full,compiled,o,d,min);
                    if (!double.IsFinite(min)) continue;
                    paths++;
                    if (diverged) different++;
                    worst=Math.Max(worst,Math.Abs(a-b));
                }
                if (different!=before) trees++;
                for (int p=0;p<opposite.Length;p++)
                {
                    int o=opposite[p],h=back ? d : o,j=back ? o : d;
                    double min=back ? _free.Homeward[h][j] : _free.Outward[h][j];
                    var (a,b,_)=audit.Read(full,compiled,o,d,min);
                    var parking=BlockParking.Costs(sites[h].Parking,sites[j].Parking);
                    double extra=back ? parking.Back : parking.Out;
                    double Price(double t)=>Math.Max(min,t+extra);
                    if (!back) days[p,k]=(Price(a),Price(b));
                    else
                    {
                        var morning=days[k,p];
                        var expected=new Commute(morning.Full,Price(a)).Eligibility;
                        if (expected==WorkEligibility.Feasible) eligible++;
                        if (expected!=new Commute(morning.Matrix,Price(b)).Eligibility) changed++;
                    }
                }
            }
            Console.WriteLine($"Transfer return={back}, roots {roots.Length}, reachable legs {paths}, changed paths {different}, affected roots {trees}, maximum price gap {worst:R} s.");
        }
        Console.WriteLine($"Transfer days {days.Length}, feasible {eligible}, changed eligibility {changed}.");
        if (changed!=0) throw new InvalidDataException("Transfer search changed daily eligibility.");
    }
}

internal sealed partial class WorkTree
{
    // Test suffix equality once per retained link, including the terminal
    // road. Equal road sequences imply equal turn and storage resources.
    internal sealed class TransferCheck(AccessRoutes routes)
    {
        private readonly int[] _next=new int[routes.Links];
        private readonly bool[] _changed=new bool[routes.Links];
        private readonly double[] _a=new double[routes.Links],_b=new double[routes.Links];

        internal void Compare(WorkTree full,WorkTree matrix,double[] costs)
        {
            Array.Fill(_next,-2);
            for (int i=0;i<full._count;i++)
            {
                var s=full.At(i);
                _next[s.Road]=s.Next;
            }
            for (int i=0;i<matrix._count;i++)
            {
                var s=matrix.At(i);
                var link=routes.Graph.Links[s.Road];
                if (!(link.CapacityPerHour>0) || s.Suffix>=i ||
                    s.Next>=0 && link.To!=routes.Graph.Links[s.Next].From)
                    throw new InvalidDataException("Invalid expanded transfer.");
                _changed[s.Road]=_next[s.Road]!=s.Next || s.Next>=0 && _changed[s.Next];
            }
            full.Fold(costs,_a,false);
            matrix.Fold(costs,_b,false);
        }

        internal (double Full,double Matrix,bool Changed) Read(WorkTree full,WorkTree matrix,int o,int d,double min)
        {
            int l=full.Entry(o),r=matrix.Entry(o);
            var gates=routes.Graph.Gates;
            if ((l<0)!=(r<0)) throw new InvalidDataException($"Changed access at {o}->{d}.");
            if (l<0) return (min,min,false);
            double access=gates[o].ConnectorSeconds+gates[d].ConnectorSeconds;
            double a=access+_a[l],b=access+_b[r];
            if (!double.IsFinite(a+b) || b<min-1e-6 || Math.Abs(a-b)>1e-6)
                throw new InvalidDataException($"Changed price at {o}->{d}, {a:R} vs {b:R}.");
            return (a,b,l!=r || _changed[r]);
        }
    }
}
