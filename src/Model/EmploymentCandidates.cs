using System.Numerics;

namespace Megablock;

// One frozen price snapshot, shared by provisional hiring and road clearing.
// Keep one bit per home/site and one per home/slot in the CURRENT tier.
// The next tier replaces the latter, even at identical wages: the workers
// still available and their reservation thresholds may have changed.
internal sealed partial class EmploymentCandidates
{
    internal readonly int Target;
    internal readonly bool Complete;
    static partial void Study(ref int target,ref bool complete);
    // Benchmark-only hooks. The player build retains the ordinary fine cache.
    partial void StudyGroups(CancellationToken token);
    partial void StudyPremium(double tau,int home,ref double[]? grouped,ref double[]? multipliers);
    private readonly Func<int,double[]> _am,_pm;
    // At most 64 MiB per price snapshot, allocated only for bidding
    // origins. Uncached rows and office premiums use the same expression.
    private readonly double[]?[] _ordinary;
    private double? _tau;
    private int _remaining=64*1024*1024/sizeof(double);
    private double[]? _premium;
    private List<(int Site,bool Office,double Count)> _slots=[];
    private readonly ulong[][] _reachable, _willing;
    private readonly TurnAccessibility? _bounds;
    private readonly int[] _offset;
    private readonly bool[] _allReachable;
    private ulong[] _vacant=[];
    private int[] _words=[];
    private int _count;

    internal EmploymentCandidates(TravelTable outward,TravelTable homeward,TurnAccessibility? bounds,
        CancellationToken token,bool live=false)
    {
        int target=live ? SimulationParameters.Labour.ContractTarget : 0;
        bool complete=live;
        Study(ref target,ref complete);
        Target=target;
        Complete=target>0 && complete;
        using var stage=SimulationProfile.Stage("priced work access");
        _bounds=bounds;
        int n=outward.Length;
        _ordinary=new double[n][];
        _reachable=new ulong[n][];
        _willing=new ulong[n][];
        _offset=new int[n+1];
        _allReachable=new bool[n];
        _am=outward.RowReader();
        _pm=homeward.RowReader();
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            var row=_reachable[h]=new ulong[(n+63)/64];
            if (bounds?.Pairs is { } pairs)
            {
                var possible=pairs.ForHome(h);
                if (possible.Count==0 || !bounds.Qualified(h,0)) continue;
                var morning=outward[h];
                var evening=homeward[h];
                foreach (int column in possible)
                {
                    int job=pairs.Jobs[column];
                    if (bounds.WorkRoute(h,job) && new Commute(morning[job],evening[job]).CanHire(true))
                        row[job>>6]|=1UL<<(job&63);
                }
                continue;
            }
            var am=_am(h);
            var pm=_pm(h);
            _allReachable[h]=true;
            for (int j=0;j<n;j++)
                if ((bounds==null || bounds.WorkCandidate(h,j,0)) && new Commute(am[j],pm[j]).CanHire(true))
                    row[j>>6]|=1UL<<(j&63);
                else _allReachable[h]=false;
        }
        if (live) StudyGroups(token);
    }

    internal bool Reach(int h,int j,int level) =>
        (_bounds==null || _bounds.Qualified(h,level)) && (_reachable[h][j>>6]&(1UL<<(j&63)))!=0;

    // Slots are in site order, with distinct office and ordinary offers.
    // Only visit reachable sites, retaining every acceptable offer regardless
    // of its gravity weight or whether it had any flow in the previous round.
    internal void BeginTier(int level,List<(int Site,bool Office,double Count)> slots,double[] applicants,
        Func<int,int,bool> accepts,CancellationToken token,Func<int,bool>? acceptsAll=null,
        double[]? premium=null)
    {
        _slots=slots;
        _premium=premium;
        using var stage=SimulationProfile.Stage("work candidate index");
        int words=(slots.Count+63)/64;
        if (_vacant.Length<words)
        {
            _vacant=new ulong[words];
            _words=new int[words];
        }
        int next=0;
        for (int j=0;j<_reachable.Length;j++)
        {
            _offset[j]=next;
            while (next<slots.Count && slots[next].Site==j) next++;
        }
        _offset[^1]=next;
        if (next!=slots.Count) throw new InvalidOperationException("Expected employment slots in site order.");
        int unrestricted=0;
        for (int h=0;h<_reachable.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var row=_willing[h];
            if (row==null || row.Length<words) row=_willing[h]=new ulong[words];
            else Array.Clear(row,0,words);
            if (applicants[h]<=0 || _bounds!=null && !_bounds.Qualified(h,level)) continue;
            bool anyPay=acceptsAll?.Invoke(h)==true;
            if (anyPay)
            {
                unrestricted++;
                if (_allReachable[h])
                {
                    // Vacancy words never include padding beyond the last slot.
                    Array.Fill(row,ulong.MaxValue,0,words);
                    continue;
                }
            }
            var sites=_reachable[h];
            for (int w=0;w<sites.Length;w++)
            for (ulong bits=sites[w];bits!=0;bits&=bits-1)
            {
                int j=(w<<6)+BitOperations.TrailingZeroCount(bits);
                for (int k=_offset[j];k<_offset[j+1];k++)
                    if (anyPay || accepts(h,k)) row[k>>6]|=1UL<<(k&63);
            }
        }
        SimulationProfile.Count("homes accepting all reachable wages",unrestricted);
    }

    internal bool Allows(int h,int k) => (_willing[h][k>>6]&(1UL<<(k&63)))!=0;

    // The scan already intersects priced access, willingness and vacancies.
    // These are the remaining restrictions in FractionalHiring.Open. Never
    // carry road answers across an auction, even on a retry in the same tier.
    internal readonly record struct Restrictions(bool[][]? Bound,CorridorBudget? Roads);
    internal bool Priced => _premium!=null;

    internal DistrictBids? BidPools(double[] jobs)
    {
        if (_bounds?.Districts is not { WeightsOnly:false } grid || grid.Count>=_reachable.Length) return null;
        return new DistrictBids(grid.WorkplaceIds,_slots,_premium!,jobs);
    }

    internal (double[] Out,double[] Back) BidTimes(int home)=>(_am(home),_pm(home));

    internal double Weigh(int home,double[] jobs,double tau,Restrictions rules,int[] slots,
        double[] decay,ref long visited,ref long reused,out int count)
    {
        count=0;
        var scan=new Scan(this,home,null,0);
        if (!scan.Next(out int k)) return 0;
        var bound=rules.Bound?[home];
        double[]? grouped=null,multipliers=null;
        StudyPremium(tau,home,ref grouped,ref multipliers);
        var am=multipliers==null ? _am(home) : null;
        var pm=multipliers==null ? _pm(home) : null;
        _tau??=tau;
        var cached=_tau==tau ? _ordinary[home] : null;
        var pairs=_bounds?.Pairs;
        if (am!=null && cached==null && _tau==tau && am.Length>Target)
        {
            int width=pairs?.ForHome(home).Count ?? am.Length;
            if (width<=_remaining)
            {
                cached=_ordinary[home]=new double[width];
                _remaining-=width;
            }
        }
        int previous=-1;
        bool room=true;
        double total=0,sum=0;
        do
        {
            visited++;
            if (bound!=null && bound[k]) continue;
            int j=_slots[k].Site;
            if (j!=previous)
            {
                previous=j;
                room=rules.Roads==null || rules.Roads.Open(home,j);
                if (multipliers==null) total=am![j]+pm![j];
            }
            if (!room) continue;
            double premium=_premium![k];
            double factor;
            if (multipliers!=null)
                factor=grouped![j]*multipliers[k];
            else if (premium!=0 || cached==null)
                factor=TrafficDemand.Gravity(1,.5*(total-premium),tau);
            else
            {
                int slot=pairs?.JobSlot(home,j) ?? j;
                if ((factor=cached[slot])==0)
                    cached[slot]=factor=TrafficDemand.Gravity(1,.5*total,tau);
                else reused++;
            }
            double weight=jobs[k]*factor;
            if (weight<=0) continue;
            slots[count++]=k;
            decay[k]=factor;
            sum+=weight;
        } while (scan.Next(out k));
        return sum;
    }

    // Rebuild at every vacancy snapshot, including after road releases.
    // During exchanges the original vacancy set is deliberately frozen.
    internal int Open(double[] jobs,double tolerance)
    {
        int count=0;
        _count=0;
        for (int first=0;first<jobs.Length;first+=64)
        {
            ulong mask=0;
            int end=Math.Min(first+64,jobs.Length);
            for (int k=first;k<end;k++)
                if (jobs[k]>tolerance) mask|=1UL<<(k&63);
            if (mask==0) continue;
            count+=BitOperations.PopCount(mask);
            _vacant[first>>6]=mask;
            _words[_count++]=first>>6;
        }
        return count;
    }

    // Ascending slot order is significant for sums, ties and pay limits.
    internal struct Scan(EmploymentCandidates? index,int home,int[]? open,int length)
    {
        private int _next, _start;
        private ulong _bits;
        internal bool Next(out int slot)
        {
            if (index==null)
            {
                slot=_next<length ? (open==null ? _next++ : open[_next++]) : -1;
                return slot>=0;
            }
            while (_bits==0)
            {
                if (_next==index._count) { slot=-1; return false; }
                int w=index._words[_next++];
                _start=w<<6;
                _bits=index._willing[home][w]&index._vacant[w];
            }
            slot=_start+BitOperations.TrailingZeroCount(_bits);
            _bits&=_bits-1;
            return true;
        }
    }
}
