using Xunit;

namespace Megablock.Tests;

// GP-135. Weights are statistical workers. Never infer individual identity
// from the part of a home/work flow that survives two consecutive rounds.
internal sealed class ConvergenceTrace
{
    // Distances from 90 min in (0,1], (1,5], (5,10], (10,15],
    // (15,30] and (30,infinity) minutes. The exact boundary is eligible.
    internal sealed class Distance
    {
        public double Workers { get; private set; }
        public double[] Bands { get; } = new double[6];
        public double Seconds { get; private set; }
        public double? MeanMinutes => Workers>0 ? Seconds/(60*Workers) : null;
        public void Add(double w,double distance)
        {
            if (w<=0) return;
            Workers+=w;
            Seconds+=w*distance;
            int bin=distance switch { <=60=>0, <=300=>1, <=600=>2, <=900=>3, <=1800=>4, _=>5 };
            Bands[bin]+=w;
        }
    }

    internal sealed class Histogram
    {
        public Distance Below { get; }=new();
        public Distance Above { get; }=new();
        public double Equal { get; private set; }
        public double Total=>Below.Workers+Equal+Above.Workers;
        public void Add(double w,double seconds)
        {
            if (!double.IsFinite(seconds) || seconds<0 || !double.IsFinite(w) || w<0)
                throw new InvalidOperationException("Invalid commute observation");
            double d=seconds-Commute.Budget;
            if (d==0) Equal+=w;
            else (d>0 ? Above : Below).Add(w,Math.Abs(d));
        }
    }

    internal sealed class Change
    {
        public double Workers { get; private set; }
        public double LongerSeconds { get; private set; }
        public double ShorterSeconds { get; private set; }
        public double? MeanAbsoluteMinutes => Workers>0 ? (LongerSeconds+ShorterSeconds)/(60*Workers) : null;
        public Distance UpFrom { get; }=new();
        public Distance UpTo { get; }=new();
        public Distance DownFrom { get; }=new();
        public Distance DownTo { get; }=new();
        public double BothWithinFive { get; private set; }
        public double EitherBeyondFifteen { get; private set; }
        public double Crossings=>UpTo.Workers+DownTo.Workers;
        public double NetAbove=>UpTo.Workers-DownTo.Workers;
        public void Add(double w,double a,double b)
        {
            if (w<=0) return;
            Workers+=w;
            LongerSeconds+=w*Math.Max(0,b-a);
            ShorterSeconds+=w*Math.Max(0,a-b);
            bool before=a>Commute.Budget, after=b>Commute.Budget;
            if (before==after) return;
            double da=Math.Abs(a-Commute.Budget),db=Math.Abs(b-Commute.Budget);
            (before ? DownFrom : UpFrom).Add(w,da);
            (before ? DownTo : UpTo).Add(w,db);
            if (Math.Max(da,db)<=300) BothWithinFive+=w;
            if (Math.Max(da,db)>900) EitherBeyondFifteen+=w;
        }
    }

    private sealed record Observation(Employment Jobs,RetailPlan Shops,double[][] Costs,Histogram Distribution);
    private Observation? _previous;

    // Price the submitted plans on the current route shares. These two
    // diagnostic mixtures never enter the hiring loop or change eligibility.
    // WorkNetwork.Load writes transient offered volumes. Times(update:false)
    // writes scratch costs only. Restore both before releasing the observer.
    private static double[][] Replay(CongestionEstimate c,WorkNetwork network,Employment jobs,RetailPlan shops)
    {
        var demand=c.Routes.Aggregate(c.Free,c.Free.Settings,default,jobs,shops,network);
        var pressure=CongestionEstimate.PriceFrozen(c.Free,c.Routes,demand,default,spillback:true);
        var delays=pressure.Resources.Select(r=>r.Delay).ToArray();
        var times=network.Times(delays,default,activeOnly:true);
        for (int h=0;h<times.Out.Length;h++)
        for (int j=0;j<times.Out[h].Length;j++)
            times.Out[h][j]+=times.Back[h][j];
        return times.Out.ToArray();
    }

    public object Measure(WorkAccess a, WorkNetwork network,CongestionEstimate c,int divide,bool replay)
    {
        var prior=_previous;
        Assert.True(network.Spillback && a.ShoppingFeedback);
        var current=new Histogram();
        var expected=new Histogram();
        var crossing=new Histogram();
        var repricing=new Change();
        var retained=new Change();
        var added=new Histogram();
        var removed=new Histogram();
        var routes=new Change();
        var work=new Change();
        var shops=new Change();
        var workplaces=a.Limited.Workplaces;
        int n=workplaces.Length;
        var costs=new double[n][];
        double[][]? routed=null, hired=null;
        if (replay && prior!=null)
        {
            try
            {
                routed=Replay(c,network,prior.Jobs,prior.Shops);
                hired=Replay(c,network,a.Limited,prior.Shops);
            }
            finally
            {
                network.Load(a.Limited,new EdgeVolume[c.Routes.Gates],(_,_,_)=>{},default);
                network.Observe(c,default);
            }
        }
        // Index only the current origin. The previous observations are
        // aligned with their sparse workplace lists.
        var priorMass=new double[n];
        var priorCost=new double[n];
        double routeAbove=0,workAbove=0,compositionAbove=0;
        for(int h=0;h<n;h++)
        {
            var row=workplaces[h];
            costs[h]=new double[row.Length];
            if (prior!=null)
            {
                var before=prior.Jobs.Workplaces[h];
                for(int p=0;p<before.Length;p++)
                {
                    var (j,w)=before[p];
                    priorMass[j]+=w;
                    priorCost[j]=prior.Costs[h][p];
                    if (routed!=null && routed[h][j]>Commute.Budget) routeAbove+=w;
                }
            }
            for(int p=0;p<row.Length;p++)
            {
                var (j,w)=row[p];
                double forecast=a.Outward[h][j]+a.Homeward[h][j];
                double observed=costs[h][p]=network.Raw(h,j,previous:true);
                current.Add(w,observed);
                expected.Add(w,forecast);
                repricing.Add(w,forecast,observed);
                if ((a.Parcels[h].X<divide)!=(a.Parcels[j].X<divide)) crossing.Add(w,observed);
                if (prior==null) continue;
                double common=Math.Min(w,priorMass[j]);
                priorMass[j]-=common;
                retained.Add(common,priorCost[j],observed);
                added.Add(w-common,observed);
                if (routed==null) continue;
                double b=routed[h][j],d=hired![h][j];
                if (b>Commute.Budget) compositionAbove+=w;
                if (d>Commute.Budget) workAbove+=w;
                routes.Add(common,priorCost[j],b);
                work.Add(common,b,d);
                shops.Add(common,d,observed);
            }
            if (prior!=null)
                foreach(var (j,_) in prior.Jobs.Workplaces[h])
                {
                    removed.Add(priorMass[j],priorCost[j]);
                    priorMass[j]=0;
                }
        }
        Assert.Equal(a.Limited.Assigned.Sum(),current.Total,4);
        Assert.Equal(current.Total,expected.Total,4);
        Assert.Equal(current.Above.Workers-expected.Above.Workers,repricing.NetAbove,4);
        if (prior!=null)
        {
            Assert.Equal(prior.Distribution.Total,retained.Workers+removed.Total,4);
            Assert.Equal(current.Total,retained.Workers+added.Total,4);
            Assert.Equal(current.Above.Workers-prior.Distribution.Above.Workers,
                retained.NetAbove+added.Above.Workers-removed.Above.Workers,4);
            if (routed!=null) Assert.Equal(retained.NetAbove,routes.NetAbove+work.NetAbove+shops.NetAbove,4);
        }
        _previous=new(a.Limited,a.Shops!,costs,current);
        return new {
            expected,current,crossing,repricing,
            transition=prior==null ? null : new {retained,added,removed},
            replay=routed==null ? null : new {
                previousAbove=prior!.Distribution.Above.Workers,routeAbove,compositionAbove,workAbove,
                finalAbove=current.Above.Workers,routes,work,shops
            }
        };
    }
}
