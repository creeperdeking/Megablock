namespace Megablock;

/// <summary>Local work reservations on a frozen service plan. Gate counts
/// and vehicle hours are estimates. One commuter can use several gates.</summary>
public sealed record WorkQueueReview(int QueuedGates, double PeakSeconds, double VehicleHours,
    double PeakBacklog, double EndBacklog, double DeadlineExcess);

internal readonly record struct WorkLimit(double Out,double Back,double Room);

/// <summary>Allow one ten-minute interval of waiting on each resource.
/// Uniform work arrivals in [i,j] must be served from i through j+1.
/// Intersecting these inequalities avoids lending the same service twice.</summary>
internal sealed class WorkQueue
{
    internal const int Seconds = TrafficSettings.Minutes*60;
    private readonly record struct Window(int Start,int Stop,double Out,double Back);
    private readonly Window[] _windows;
    private readonly SharedService.Period[] _bins;
    internal double[] PeakWait { get; }
    internal WorkQueueReview? Review { get; private set; }

    internal WorkQueue(SharedService.Period[] bins,int gates)
    {
        _bins=bins;
        PeakWait=new double[gates];
        var windows=new List<Window>();
        for(int i=0;i<bins.Length;i++)
        {
            // With a uniform rate and service, the worst excess starts
            // at the start of the run (or there is no growing queue).
            if(i>0 && bins[i]==bins[i-1]) continue;
            double am=0,pm=0;
            for(int j=i;j<bins.Length;j++)
            {
                var f=bins[j].Profile;
                if(f.WorkOut+f.WorkBack==0) break; // any earlier work must clear here
                am+=f.WorkOut;
                pm+=f.WorkBack;
                windows.Add(new(i,Math.Min(j+2,bins.Length),am,pm));
            }
        }
        // Increasing AM/PM ratio allows dominated bounds to be removed
        // in two linear scans per resource, even for custom mixed peaks.
        _windows=windows.OrderBy(w=>w.Back==0 ? double.PositiveInfinity : w.Out/w.Back).ToArray();
    }

    internal void Compile(int gate,List<WorkLimit> limits)
    {
        limits.Clear();
        Span<double> sum=stackalloc double[TrafficSettings.Steps+1];
        sum[0]=0;
        for(int b=0;b<_bins.Length;b++) sum[b+1]=sum[b]+_bins[b].Room[gate];
        // An earlier bound with at least as large an outward coefficient
        // per unit of room also has at least as large a return coefficient.
        double maxOut=-1;
        WorkLimit? backOnly=null;
        foreach(var w in _windows)
        {
            double room=sum[w.Stop]-sum[w.Start];
            if(w.Out==0)
            {
                if(backOnly is not {} best || room*best.Back<best.Room*w.Back)
                    backOnly=new(0,w.Back,room);
                continue;
            }
            double a=room>0 ? w.Out/room : double.PositiveInfinity;
            if(a<=maxOut) continue;
            maxOut=a;
            limits.Add(new(w.Out,w.Back,room));
        }
        // Scan backwards. The final pure-outward bound is the tightest.
        double maxBack=-1;
        int pos=limits.Count;
        for(int i=limits.Count-1;i>=0;i--)
        {
            var c=limits[i];
            double b=c.Back==0 ? 0 : c.Room>0 ? c.Back/c.Room : double.PositiveInfinity;
            if(b<=maxBack) continue;
            maxBack=b;
            limits[--pos]=c;
        }
        if(pos>0) limits.RemoveRange(0,pos);
        if(backOnly is {} pm && (pm.Room==0 || pm.Back/pm.Room>maxBack)) limits.Add(pm);
    }

    // Protect the service actually used by work, including any previous
    // bin's queued vehicles. Unused service can support revised shopping.
    internal void LimitShopping(EdgeVolume[] proposed,double[] grants)
    {
        for (int g=0;g<proposed.Length;g++)
        {
            var v=proposed[g];
            if (v.WorkOut+v.WorkBack<=0 || v.ShopOut+v.ShopBack<=0) continue;
            double pending=0;
            foreach (var bin in _bins)
            {
                var f=bin.Profile;
                pending+=v.WorkOut*f.WorkOut+v.WorkBack*f.WorkBack;
                double used=Math.Min(pending,bin.Room[g]);
                pending-=used;
                double asked=v.ShopOut*f.ShopOut+v.ShopBack*f.ShopBack;
                if (asked>0 && used>0)
                    grants[g]=Math.Min(grants[g],Math.Max(0,bin.Supply[g]-used)/asked);
            }
        }
    }

    // Independent chronological replay on the final, reloaded work flows.
    // The second queue measures whether revised shopping would displace
    // reserved work. It never gives work credit for a different signal plan.
    internal double Verify(EdgeVolume[] actual)
    {
        int queued=0;
        double area=0,peak=0,tail=0,excess=0,overlap=0;
        Array.Clear(PeakWait);
        for(int g=0;g<actual.Length;g++)
        {
            var v=actual[g];
            if(v.WorkOut+v.WorkBack<=0) continue;
            double Revised(SharedService.Period p) => Math.Max(0,p.Supply[g]
                -v.ShopOut*p.Profile.ShopOut-v.ShopBack*p.Profile.ShopBack);
            double q=0,revised=0;
            for(int b=0;b<_bins.Length;b++)
            {
                var p=_bins[b];
                double flow=v.WorkOut*p.Profile.WorkOut+v.WorkBack*p.Profile.WorkBack;
                double room=p.Room[g];
                double end=Math.Max(0,q+flow-room);
                revised=Math.Max(0,revised+flow-Revised(p));
                var next=b+1<_bins.Length ? _bins[b+1] : null;
                double due=next?.Room[g]??0;
                excess=Math.Max(excess,end-due);
                overlap=Math.Max(overlap,revised-(next==null ? 0 : Revised(next)));
                if(!(excess<=1e-7)) throw new InvalidOperationException("Work queue missed its service deadline.");
                peak=Math.Max(peak,end);
                // Area of a linearly growing queue or a triangle when it drains.
                double mean=.5*(q+end);
                if(room-flow>q) mean*=q/(room-flow);
                area+=mean;
                if(flow>0 && Math.Max(q,end)>1e-8)
                {
                    // The largest wait occurs at a bin endpoint or where
                    // the last available service in this bin is taken.
                    double first=room>0 ? q/room : 1;
                    double last=due>0 ? end/due : 0;
                    double cross=Math.Clamp((q+flow-room)/flow,0,1);
                    PeakWait[g]=Math.Max(PeakWait[g],Seconds*Math.Max(cross,Math.Max(first,last)));
                }
                q=end;
            }
            tail+=q;
            if(PeakWait[g]>0) queued++;
        }
        Review=new(queued,PeakWait.Length>0?PeakWait.Max():0,area*Seconds/3600,peak,tail,excess);
        return overlap;
    }
}
