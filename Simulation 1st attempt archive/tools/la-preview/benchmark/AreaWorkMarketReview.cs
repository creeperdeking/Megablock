namespace Megablock;

internal static partial class CombinedStudy
{
    internal static SimulationArea[] MarketAreas=[];
    internal static WorkNetwork? MarketNetwork;
}

// GP-187. Both prices include each grid's own opening work and shopping
// pressure. Use the same detailed worker weights to compare trip costs.
internal sealed partial class WorkNetwork
{
    private const string MarketFile="gp187-513";

    internal void SaveMarketPrices(WorkAccess current,CancellationToken token)
    {
        var areas=CombinedStudy.MarketAreas;
        if (areas.Length!=513 || _pairs!=null || !Coordinate || !Spillback || _initialized)
            throw new InvalidDataException("Expected a fresh 513-market opening.");
        var p=CongestionEstimate.Price(_free,_routes,current.Limited,token,current.Shops,this);
        var read=ReviewPrices(p.Resources.Select(r=>r.Delay).ToArray(),token);
        var workers=current.Limited.Workplaces;
        double n=0,am=0,pm=0,within=0;
        for (int h=0;h<areas.Length;h++)
            foreach (var (j,w) in workers[h])
            {
                var price=read(h,j);
                n+=w; am+=price.Out*w; pm+=price.Back*w;
                if (price.Total<=Commute.Budget) within+=w;
            }
        Console.WriteLine($"GP-187 mixed workers {n:R} out {am/n:R} back {pm/n:R} eligible {within:R} pressure {p.Spillback}");
        CombinedStudy.Write(MarketFile,writer=>
        {
            writer.Write(areas.Length);
            for (int h=0;h<areas.Length;h++)
            {
                writer.Write(areas[h].Members.Length);
                foreach (int i in areas[h].Members) writer.Write(i);
                for (int j=0;j<areas.Length;j++)
                {
                    var price=read(h,j);
                    writer.Write(price.Out);
                    writer.Write(price.Back);
                }
            }
        },token);
    }

    internal void CompareMarkets((int Destination,double Workers)[][] rows,CancellationToken token)
    {
        var areas=CombinedStudy.MarketAreas;
        if (areas.Length!=5638 || _pairs!=null || rows.Length!=areas.Length)
            throw new InvalidDataException("Expected the LA ordinary grid.");
        using var r=CombinedStudy.Read(MarketFile);
        int n=r.ReadInt32();
        if (n!=513) throw new InvalidDataException();
        var group=new Dictionary<int,int>();
        var prices=new Commute[n,n];
        for (int h=0;h<n;h++)
        {
            int count=r.ReadInt32();
            for (int k=0;k<count;k++) group.Add(r.ReadInt32(),h);
            for (int j=0;j<n;j++) prices[h,j]=new(r.ReadDouble(),r.ReadDouble());
        }
        CombinedStudy.End(r);
        // A detailed area must be nested wholly inside one pooled market.
        var parent=areas.Select(a=>a.Members.Select(i=>group[i]).Distinct().Single()).ToArray();
        if (group.Count!=12726 || parent.Distinct().Count()!=n) throw new InvalidDataException();
        var control=SupplyPrices.Read(384,AreaWork.Key(_routes.Graph,_free.Settings),_routes.Gates);
        var read=ReviewPrices(control.Work,token);
        double weight=0,missing=0,am=0,pm=0,x=0,y=0,err=0,outErr=0,backErr=0,over5=0,over15=0;
        double eligible=0,lost=0,gained=0,local=0,near=0,nearFlip=0;
        int pairs=0;
        for (int h=0;h<areas.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (j,w) in rows[h])
            {
                var a=read(h,j);
                var b=prices[parent[h],parent[j]];
                if (!double.IsFinite(a.Total)) throw new InvalidDataException("Unpriced detailed assignment.");
                if (!double.IsFinite(b.Total)) {missing+=w;continue;}
                pairs++;
                weight+=w;
                am+=w*a.Out; pm+=w*a.Back; x+=w*b.Out; y+=w*b.Back;
                double gap=Math.Abs(a.Total-b.Total);
                err+=w*gap; outErr+=w*Math.Abs(a.Out-b.Out); backErr+=w*Math.Abs(a.Back-b.Back);
                if (gap>300) over5+=w;
                if (gap>900) over15+=w;
                if (parent[h]==parent[j]) local+=w;
                bool ok=a.Total<=Commute.Budget,other=b.Total<=Commute.Budget;
                if (ok) eligible+=w;
                if (ok&&!other) lost+=w;
                if (!ok&&other) gained+=w;
                if (Math.Abs(a.Total-Commute.Budget)<=300)
                {
                    near+=w;
                    if (ok!=other) nearFlip+=w;
                }
            }
        }
        Console.WriteLine($"GP-187 pairs {pairs} workers {weight:R} missing {missing:R} same-market {local:R}");
        Console.WriteLine($"GP-187 detailed out {am/weight:R} back {pm/weight:R} mixed out {x/weight:R} back {y/weight:R}");
        Console.WriteLine($"GP-187 absolute seconds out {outErr/weight:R} back {backErr/weight:R} day {err/weight:R} over5 {over5:R} over15 {over15:R}");
        Console.WriteLine($"GP-187 eligible {eligible:R} lost {lost:R} gained {gained:R} near {near:R} nearFlip {nearFlip:R}");
    }
}
