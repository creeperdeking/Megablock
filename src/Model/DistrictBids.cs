namespace Megablock;

// Group the dense first completion pass of a live wage auction.
// One home still owns its entire pay ledger. Pools never cross a job tier,
// district, wage or sector. Rebuild membership at each vacancy snapshot.
internal sealed class DistrictBids
{
    private const double Tiny=SimulationParameters.Solver.Tolerance;
    private readonly int[] _pool,_site;
    private readonly Pool[] _pools;

    private sealed class Pool
    {
        internal readonly List<int> Slots=new();
        internal double Capacity,Demand,Factor;
        internal int Cursor;
        // Scratch for the current home.
        internal int Seen,Proxy;
        internal double Min,Max,Weight,Limit;
    }

    internal DistrictBids(int[] ids,List<(int Site,bool Office,double Count)> slots,double[] premium,double[] jobs)
    {
        var index=new Dictionary<(int District,bool Office,double Premium),int>();
        var pools=new List<Pool>();
        _pool=new int[jobs.Length];
        _site=new int[jobs.Length];
        for (int k=0;k<jobs.Length;k++)
        {
            if (jobs[k]<=Tiny) continue;
            var (site,office,_)=slots[k];
            int district=ids[site];
            // Defensively isolate any position outside the frozen job axis.
            var key=(district<0 ? ~site : district,office,premium[k]);
            if (!index.TryGetValue(key,out int id))
            {
                index.Add(key,id=pools.Count);
                pools.Add(new Pool());
            }
            _site[k]=site;
            _pool[k]=id;
            pools[id].Slots.Add(k);
            pools[id].Capacity+=jobs[k];
        }
        _pools=pools.ToArray();
    }

    internal int Clear(double[] workers,double[] waiting,double[] jobs,double tau,CancellationToken token,
        PayBids bids,EmploymentCandidates candidates,AssignmentRows trips,TurnWorkspace.ProposalScratch scratch,
        EmploymentCandidates.Restrictions rules)
    {
        using var stage=SimulationProfile.Stage("district proposals");
        var rows=new (int Key,double Amount)[waiting.Length][];
        var demand=new double[jobs.Length];
        var mask=new bool[jobs.Length];
        var pending=new List<(int Origin,int Destination,double Amount)>();
        var weights=scratch.Weights;
        int[] open=scratch.Open;
        var decay=scratch.Decay;
        long visits=0,reuse=0,fine=0,combined=0,groups=0,expanded=0,possible=0;
        int offers=0;
        int vacancies=candidates.Open(jobs,Tiny);
        for (int h=0;h<waiting.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            if (waiting[h]<=Tiny) continue;
            possible+=vacancies;
            candidates.Weigh(h,jobs,tau,rules,open,decay,ref visits,ref reuse,out int count);
            fine+=count;
            if (count==0) continue;
            var (am,pm)=candidates.BidTimes(h);
            for (int i=0;i<count;i++)
            {
                int k=open[i],j=_site[k];
                var pool=_pools[_pool[k]];
                if (pool.Slots.Count==1) continue;
                if (pool.Seen++==0)
                {
                    pool.Weight=0;
                    pool.Min=pool.Limit=double.PositiveInfinity;
                    pool.Max=0;
                }
                double t=am[j]+pm[j];
                pool.Min=Math.Min(pool.Min,t);
                pool.Max=Math.Max(pool.Max,t);
                pool.Weight+=jobs[k]*decay[k];
                double limit=bids.BidLimit(h,k);
                if (limit<pool.Limit) (pool.Limit,pool.Proxy)=(limit,k);
            }
            weights.Clear();
            for (int i=0;i<count;i++)
            {
                int k=open[i];
                var pool=_pools[_pool[k]];
                // Every open member must have survived this home's exact
                // eligibility, vacancy, trial, wage and road filters.
                if (pool.Seen==pool.Slots.Count && pool.Max<=pool.Min+EmploymentDistricts.Spread)
                {
                    if (k!=pool.Proxy) continue;
                    // Charge the entire proposal to the tightest nested pay
                    // limit. Any eventual member can only relax this bound.
                    mask[k]=true;
                    weights.Add((k,pool.Weight));
                    combined+=pool.Seen;
                    groups++;
                }
                else weights.Add((k,jobs[k]*decay[k]));
            }
            pending.Clear();
            bids.Propose(h,weights,waiting[h],pending);
            var row=rows[h]=new (int,double)[pending.Count];
            for (int i=0;i<row.Length;i++)
            {
                var (_,k,amount)=pending[i];
                if (mask[k])
                {
                    int id=_pool[k];
                    _pools[id].Demand+=amount;
                    row[i]=(~id,amount);
                }
                else
                {
                    demand[k]+=amount;
                    row[i]=(k,amount);
                }
            }
            offers=checked(offers+row.Length);
            for (int i=0;i<count;i++)
            {
                int k=open[i];
                mask[k]=false;
                _pools[_pool[k]].Seen=0;
            }
        }
        SimulationProfile.Count("indexed proposal candidates",visits);
        SimulationProfile.Count("open worker slot pairs",possible);
        SimulationProfile.Count("reused work gravity factors",reuse);
        SimulationProfile.Count("completion candidates before pooling",fine);
        SimulationProfile.Count("candidates combined",combined);
        SimulationProfile.Count("pooled wage weights",groups);
        SimulationProfile.Count("completion auction bids",offers);

        stage.Next("district acceptance");
        var quota=new double[jobs.Length];
        // Freeze competition. A partial catchment bids on individual slots.
        // Each slot has a single capacity shared by both kinds of demand.
        foreach (var pool in _pools)
        {
            double accepted=0;
            foreach (int k in pool.Slots)
            {
                double share=pool.Demand*(jobs[k]/pool.Capacity);
                double total=share+demand[k];
                double factor=total>jobs[k] ? jobs[k]/total : 1;
                demand[k]=factor;
                accepted+=quota[k]=share*factor;
            }
            pool.Factor=pool.Demand>0 ? Math.Min(1,accepted/pool.Demand) : 0;
        }
        // Sparse transportation of the accepted pool quantities. Walk each
        // quota once, using stable shuffled homes to avoid spatial index order.
        var order=Enumerable.Range(0,rows.Length).Where(h=>rows[h]!=null)
            .OrderBy(h=>unchecked((uint)h*2654435761u));
        foreach (int h in order)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (key,amount) in rows[h])
            {
                if (key>=0)
                {
                    Book(h,key,amount*demand[key]);
                    continue;
                }
                var pool=_pools[~key];
                double left=amount*pool.Factor;
                while (left>0 && pool.Cursor<pool.Slots.Count)
                {
                    int k=pool.Slots[pool.Cursor];
                    double take=Math.Min(left,quota[k]);
                    Book(h,k,take);
                    quota[k]-=take;
                    left-=take;
                    if (quota[k]==0) pool.Cursor++;
                }
                if (left>1e-7) throw new InvalidOperationException("District quotas did not balance.");
            }
        }
        SimulationProfile.Count("district pass slot bookings",expanded);
        return offers;

        void Book(int h,int k,double amount)
        {
            if (amount>Math.Min(waiting[h],jobs[k])+1e-7)
                throw new InvalidOperationException("District grant exceeds a fine margin.");
            double take=Math.Min(amount,Math.Min(waiting[h],jobs[k]));
            if (take<=0) return;
            bids.Book(h,k,take);
            trips.Add(h,k,take);
            waiting[h]-=take;
            workers[h]-=take;
            jobs[k]-=take;
            expanded++;
        }
    }
}
