using Xunit;

namespace Megablock.Tests;

public sealed class EmploymentCandidateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveWeightsMatchScalarAuction(bool mapped)
    {
        const int n=100;
        var am=TravelTable.Create(n,mapped);
        var pm=am.Transpose();
        for (int h=0;h<n;h++)
        for (int j=0;j<n;j++)
            am[h][j]=h==j ? 0 : h+j*21;
        am[0][9]=5401;
        var workers=Enumerable.Repeat(18d,n).ToArray();
        workers[0]=170;
        var index=new EmploymentCandidates(am,pm,null,default,live:true);
        var slots=Enumerable.Range(0,2*n).Select(k=>(Site:k/2,Office:k%2==0,Count:12d)).ToList();
        var bound=new bool[n][];
        bound[1]=slots.Select(s=>s.Site%7==0).ToArray();
        var read=WorkAccess.CostReader(am,pm);
        var profile=new SimulationProfile();
        for (int tier=2;tier>=0;tier--)
        {
            var premium=slots.Select(s=>s.Office ? tier*30d : 0).ToArray();
            var jobs=slots.Select((s,k)=>k%9==tier ? 0 : s.Count).ToArray();
            index.BeginTier(tier,slots,workers,(h,k)=>(h+k)%13!=0,default,premium:premium);
            bool Allowed(int h,int k)=>index.Allows(h,k) && bound[h]?[k]!=true;
            double Cost(int h,int k)=>.5*(read(h,slots[k].Site).Total-premium[k]);
            TrafficDemand.Allocation Run(bool fast)=>TrafficDemand.AllocateCapacity(workers,jobs,Allowed,Cost,
                tier==0 ? 900 : 1200,default,true,bids:new PayBids(n,jobs.Length,(h,k)=>workers[h]*(k%2==0 ? .8 : 1)),
                candidates:index,restrictions:fast ? new(bound,null) : null);
            var scalar=Run(false);
            var actual=tier==1 ? profile.Measure(()=>Run(true)) : Run(true);
            Assert.Equal(scalar.Assigned,actual.Assigned);
            Assert.Equal(scalar.Unmatched,actual.Unmatched);
            Assert.Equal(scalar.Residual,actual.Residual);
            Assert.Equal(scalar.Vacant,actual.Vacant);
            for (int h=0;h<n;h++) Assert.Equal(scalar.ByOrigin[h],actual.ByOrigin[h]);
        }
        Assert.True(profile.Counts["sampled out work offers"]>0);
        Assert.True(profile.Counts["reused work gravity factors"]>0);
        Assert.True(profile.Stages.ContainsKey("complete sampled bids"));
    }

    [Fact]
    public void GuaranteedPayStillRequiresAccessAndRealVacancies()
    {
        const int n=66;
        var am=TravelTable.Create(n,false);
        var pm=am.Transpose();
        am[0][65]=double.PositiveInfinity;
        var index=new EmploymentCandidates(am,pm,null,default);
        var workers=Enumerable.Repeat(1d,n).ToArray();
        workers[2]=0;
        var slots=Enumerable.Range(0,n).Select(j=>(j,false,1d)).ToList();
        index.BeginTier(0,slots,workers,(_,_)=>throw new InvalidOperationException(),default,_=>true);
        double[] vacant=new double[n];
        vacant[1]=1e-5;
        vacant[64]=2;
        vacant[65]=1;
        int[] Scan(int h,double threshold)
        {
            index.Open(vacant,threshold);
            var scan=new EmploymentCandidates.Scan(index,h,null,0);
            var result=new List<int>();
            while (scan.Next(out int k)) result.Add(k);
            return result.ToArray();
        }
        Assert.Equal(new[]{64},Scan(0,1e-4));
        Assert.Equal(new[]{64,65},Scan(1,1e-4));
        Assert.Empty(Scan(2,1e-4));
        Assert.Equal(new[]{1,64,65},Scan(1,1e-8));
        vacant[64]=vacant[65]=0;
        Assert.Empty(Scan(1,1e-4));
        index.BeginTier(0,slots,workers,(_,k)=>k==64,default);
        Assert.Empty(Scan(1,1e-8));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexedHiringMatchesEveryOpenSlot(bool mapped)
    {
        const int n=70;
        var mix=new Levels(0,0,1,0,0);
        var sites=Enumerable.Range(0,n).Select(i=>new TrafficParcel(i,0,1,1,100,20,1)
            { Qualifications=new(mix,mix,mix,mix) }).ToArray();
        var am=TravelTable.Create(n,mapped);
        var pm=am.Transpose();
        for (int j=1;j<n;j++)
        {
            am[0][j]=1800;
            pm[0][j]=3700;
        }
        pm[0][31]=3300;
        pm[0][32]=3600;
        pm[0][33]=3600.01;
        pm[0][61]=double.NaN;
        pm[0][62]=-1;
        pm[0][63]=double.PositiveInfinity;
        pm[0][64]=3200;
        var bounds=new TurnAccessibility(sites,am,pm,default);
        var index=new EmploymentCandidates(am,pm,bounds,default);
        var slots=Enumerable.Range(0,n*2).Select(k=>(Site:k/2,Office:k%2==0,Count:1d)).ToList();
        var workers=new double[n];
        workers[0]=18;
        workers[1]=7;
        var jobs=Enumerable.Repeat(1d,slots.Count).ToArray();
        jobs[0]=jobs[1]=jobs[128]=jobs[129]=0;
        bool Accept(int h,int k) => h==0 ? k!=62 : k%3==0;
        index.BeginTier(2,slots,workers,Accept,default);
        Assert.True(index.Allows(0,63));
        Assert.True(index.Allows(0,64));
        Assert.True(index.Allows(0,65));
        Assert.False(index.Allows(0,62));
        foreach (int k in new[]{66,122,124,126}) Assert.False(index.Allows(0,k));
        Assert.False(index.Reach(0,32,3));

        bool retry=false;
        void Compare()
        {
            bool Reach(int h,int k) => bounds.WorkCandidate(h,k/2,2) &&
                new Commute(am[h][k/2],pm[h][k/2]).CanHire(true) && Accept(h,k);
            bool Road(int h,int k) => !retry || k!=64;
            TrafficDemand.Allocation Run(EmploymentCandidates? candidates) =>
                TrafficDemand.AllocateCapacity(workers,jobs,
                    (h,k)=>(candidates?.Allows(h,k) ?? Reach(h,k)) && Road(h,k),
                    (h,k)=>am[h][k/2]+k,1200,default,true,priority:[new(0,63,.5)],
                    bids:new PayBids(n,jobs.Length,(h,k)=>k%2==0 ? 2 : 20),candidates:candidates);
            var expected=Run(null);
            var profile=new SimulationProfile();
            var actual=profile.Measure(()=>Run(index));
            Assert.True(profile.Counts["indexed proposal candidates"]<profile.Counts["open worker slot pairs"]/2);
            Assert.Equal(expected.Assigned,actual.Assigned);
            Assert.Equal(expected.Unmatched,actual.Unmatched);
            Assert.Equal(expected.Residual,actual.Residual);
            Assert.Equal(expected.Vacant,actual.Vacant);
            Assert.Equal(expected.Recovered,actual.Recovered);
            for (int h=0;h<n;h++) Assert.Equal(expected.ByOrigin[h],actual.ByOrigin[h]);
            Assert.Contains(actual.ByOrigin[0],p=>p.Destination==(retry ? 129 : 64));
        }
        Compare();
        retry=true;
        jobs[129]=9;
        Compare();

        // A new tier can reverse sector preferences. A price update can
        // change eligibility without changing the original free-flow bound.
        index.BeginTier(1,slots,workers,(_,k)=>k==62,default);
        Assert.True(index.Allows(0,62));
        Assert.False(index.Allows(0,63));
        pm[0][31]=4200;
        var repriced=new EmploymentCandidates(am,pm,bounds,default);
        Assert.False(repriced.Reach(0,31,1));
        Assert.True(index.Reach(0,31,1));
        Assert.Throws<OperationCanceledException>(()=>index.BeginTier(1,slots,workers,Accept,new(true)));
    }
}
