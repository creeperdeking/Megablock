namespace Megablock;

// The input is already grouped by home for PM. Index the same slots by
// workplace for AM. Never collapse two different jobs at the same site:
// the labour market needs one ordered release per original bid.
internal sealed class RefillBatch(int sites,int traceLimit=1<<20)
{
    // Both peaks must be reloaded if either leg cuts an offer. The two
    // trees are rooted at different sites, even for the same worker.
    internal readonly Trace Morning=new(sites,traceLimit), Evening=new(sites,traceLimit);

    // Up to 16 MiB per direction. Record individual additions, not their
    // sum, so replay interleaves exactly with recomputed destination trees.
    // A partial or absent trace always falls back to the full calculation.
    internal sealed class Trace(int sites,int limit)
    {
        private readonly List<(int Road,double Amount)> _loads=new();
        private readonly int[] _begin=new int[sites],_end=new int[sites];
        internal readonly bool[] Changed=new bool[sites];
        private bool _valid;

        internal void Reset()
        {
            _loads.Clear();
            Array.Fill(_end,-1);
            Array.Clear(Changed);
        }

        internal Trace? Start(int d)
        {
            _begin[d]=_loads.Count;
            _valid=_loads.Count<limit;
            return _valid ? this : null;
        }

        internal void Record(int road,double amount)
        {
            if (_loads.Count<limit) _loads.Add((road,amount));
            else _valid=false;
        }

        internal void Invalidate() => _valid=false;
        internal void Finish(int d) => _end[d]=_valid ? _loads.Count : -1;

        internal bool NeedsGrant(int d,double[] grants)
        {
            if (_end[d]<0) return true;
            for (int i=_begin[d];i<_end[d];i++)
                if (grants[_loads[i].Road]<1) return true;
            return false;
        }

        internal bool Replay(int d,double[] loads)
        {
            if (Changed[d] || _end[d]<0) return false;
            for (int i=_begin[d];i<_end[d];i++)
            {
                var (road,amount)=_loads[i];
                loads[road]+=amount;
            }
            return true;
        }
    }

    internal readonly record struct Bid(int Home,int Index);
    private readonly int[] _next=new int[sites];
    internal readonly int[] Jobs=new int[sites+1], Homes=new int[sites+1];
    internal Bid[] ByJob=[];
    internal double[] Ratios=[];
    // Stamp the origin once per destination. Slot order within a home
    // need not be site order, even after sorting by the amount hired.
    internal readonly int[] Seen=new int[sites];
    internal readonly double[] Grant=new double[sites];

    internal void Index((int Destination,double Workers)[][] rows,Func<int,int> site,int count,
        CancellationToken token)
    {
        Morning.Reset();
        Evening.Reset();
        if (count>ByJob.Length)
        {
            ByJob=new Bid[count];
            Ratios=new double[count];
        }
        Array.Clear(Jobs);
        for (int h=0;h<rows.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            Homes[h+1]=Homes[h]+rows[h].Length;
            foreach (var bid in rows[h]) Jobs[site(bid.Destination)+1]++;
        }
        for (int j=0;j<sites;j++)
        {
            Jobs[j+1]+=Jobs[j];
            _next[j]=Jobs[j];
        }
        for (int h=0;h<rows.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            for (int i=0;i<rows[h].Length;i++)
                ByJob[_next[site(rows[h][i].Destination)]++]=new(h,i);
        }
    }
}

internal sealed partial class WorkDirection
{
    // One directed sweep per active route branch. This is also used for
    // both complete-market loads, whose inputs are already site totals.
    internal void CorridorLoads(double vehicles,WorkOffers offers,CancellationToken token)
    {
        var read=offers.Reader(_back);
        Array.Clear(Load);
        int destination=0;
        foreach (int d in _destinations)
        {
            token.ThrowIfCancellationRequested();
            var row=_rows[d];
            var offered=read(destination++);
            void Sweep(WorkTree tree,bool other)
            {
                _roads.Begin(tree,_sites.Length);
                _roads.Clear();
                foreach (int i in row.Columns)
                {
                    if (offered[i]<=0) continue;
                    double part=row.Other==null ? 1 : other ? row[i].Share : 1-row[i].Share;
                    _roads.Add(_origins[i],vehicles*offered[i]*part);
                }
                _roads.Push(Load);
            }
            Sweep(row.Direct,false);
            if (row.Other!=null) Sweep(row.Other,true);
        }
    }

    internal enum RefillPass { Request, Grant, Reload }

    internal void SweepRefill(RefillBatch batch,(int Destination,double Workers)[][] rows,
        Func<int,int> site,double vehicles,RefillPass pass,CancellationToken token)
    {
        if (pass==RefillPass.Grant)
        {
            RefillGrants(batch,rows,site,token);
            return;
        }
        Array.Clear(Load);
        var offsets=_back ? batch.Homes : batch.Jobs;
        var trace=_back ? batch.Evening : batch.Morning;
        long replayed=0,unused=0;
        foreach (int d in _destinations)
        {
            int begin=offsets[d],end=offsets[d+1];
            if (begin==end) continue;
            token.ThrowIfCancellationRequested();
            if (pass==RefillPass.Reload && trace.Replay(d,Load))
            {
                replayed+=end-begin;
                continue;
            }
            var record=pass==RefillPass.Request ? trace.Start(d) : null;
            var row=_rows[d];
            // Read each offer and route split once. Accumulate the branches
            // separately and publish direct first, in the original order.
            _roads.Begin(row.Direct,_sites.Length);
            _roads.Clear();
            bool alternate=false;
            for (int p=begin;p<end;p++)
            {
                var (home,index)=_back ? new RefillBatch.Bid(d,p-begin) : batch.ByJob[p];
                var (slot,workers)=rows[home][index];
                int origin=_back ? site(slot) : home;
                double share=row.Other==null ? 0 : row[_slot[origin]].Share;
                if (pass==RefillPass.Reload) workers*=batch.Ratios[batch.Homes[home]+index];
                double amount=workers*vehicles;
                if (share!=1)
                {
                    double direct=amount*(1-share);
                    if (direct<=0) record?.Invalidate();
                    _roads.Add(origin,direct);
                }
                if (share==0) continue;
                if (!alternate)
                {
                    _alternateGrants.Begin(row.Other!,_sites.Length);
                    _alternateGrants.Clear();
                    alternate=true;
                }
                double detour=amount*share;
                if (detour<=0) record?.Invalidate();
                _alternateGrants.Add(origin,detour);
            }
            _roads.Push(Load,record);
            if (alternate) _alternateGrants.Push(Load,record);
            else if (row.Other!=null) unused++;
            if (pass==RefillPass.Request) trace.Finish(d);
        }
        SimulationProfile.Count("unused refill detour sweeps",unused);
        if (pass==RefillPass.Reload) SimulationProfile.Count("unchanged refill legs replayed",replayed);
    }

    private readonly WorkTree.RoadSweep _alternateGrants=new();

    // Joint road inequalities produce the same per-link grant for both
    // peaks. A tree shared by the two directions needs only one fold.
    // Detours and branch shares remain directional. Request and reload
    // still add each slot separately, preserving floating-point order.
    internal void RefillGrants(RefillBatch batch,(int Destination,double Workers)[][] rows,
        Func<int,int> site,CancellationToken token,WorkDirection? paired=null)
    {
        Array.Clear(batch.Seen);
        long pairs=0,shared=0,skipped=0;
        var trace=_back ? batch.Evening : batch.Morning;
        for (int d=0;d<rows.Length;d++)
        {
            token.ThrowIfCancellationRequested();
            var offsets=_back ? batch.Homes : batch.Jobs;
            bool first=offsets[d]!=offsets[d+1];
            bool second=paired!=null && batch.Homes[d]!=batch.Homes[d+1];
            if (first && !trace.NeedsGrant(d,Grant))
            {
                skipped+=offsets[d+1]-offsets[d];
                first=false;
            }
            if (second && !batch.Evening.NeedsGrant(d,paired!.Grant))
            {
                skipped+=batch.Homes[d+1]-batch.Homes[d];
                second=false;
            }
            if (!first && !second) continue;
            if (first)
            {
                _roads.Begin(_rows[d].Direct,_sites.Length);
                _roads.Fold(Grant);
                pairs+=ApplyGrants(d,batch,rows,site,_roads);
            }
            if (!second) continue;
            if (first && ReferenceEquals(_rows[d].Direct,paired!._rows[d].Direct)) shared++;
            else
            {
                _roads.Begin(paired!._rows[d].Direct,_sites.Length);
                _roads.Fold(paired.Grant);
            }
            pairs+=paired!.ApplyGrants(d,batch,rows,site,_roads);
        }
        SimulationProfile.Count("directional refill pairs",pairs);
        SimulationProfile.Count("unconstrained refill legs skipped",skipped);
        SimulationProfile.Count("shared refill tree folds",shared);
    }

    private int ApplyGrants(int d,RefillBatch batch,(int Destination,double Workers)[][] rows,
        Func<int,int> site,WorkTree.RoadSweep direct)
    {
        var row=_rows[d];
        if (row.Other!=null)
        {
            _alternateGrants.Begin(row.Other,_sites.Length);
            _alternateGrants.Fold(Grant);
        }
        var offsets=_back ? batch.Homes : batch.Jobs;
        int begin=offsets[d],end=offsets[d+1],unique=0;
        // The two directions can interleave and use the same origin index.
        // Keep separate stamps so neither can reuse the other's ratio.
        int stamp=_back ? -d-1 : d+1;
        for (int p=begin;p<end;p++)
        {
            var (h,i)=_back ? new RefillBatch.Bid(d,p-begin) : batch.ByJob[p];
            int origin=_back ? site(rows[h][i].Destination) : h;
            if (batch.Seen[origin]!=stamp)
            {
                unique++;
                batch.Seen[origin]=stamp;
                double share=row.Other==null ? 0 : row[_slot[origin]].Share;
                double ratio=share==1 ? 1 : direct.Ratio(origin);
                if (share!=0) ratio=Math.Min(ratio,_alternateGrants.Ratio(origin));
                batch.Grant[origin]=ratio;
                if (ratio<1)
                {
                    batch.Morning.Changed[_back ? origin : d]=true;
                    batch.Evening.Changed[h]=true;
                }
            }
            int id=batch.Homes[h]+i;
            batch.Ratios[id]=Math.Min(batch.Ratios[id],batch.Grant[origin]);
        }
        return unique;
    }
}
