using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace Megablock.Tests;

public partial class FocusedTraffic
{
    // One complete signal. Accesses on the perimeter share supply with post-service outsiders.
    sealed class Replay
    {
        readonly PhysicalRunInput p;
        readonly int focal, exit, parts;
        readonly int[] roads, exits, queues, slots, cells;
        readonly Dictionary<int,int> local;
        readonly UrbanNodeAllocator node;
        readonly LinkBoundaries links;
        readonly AggregateReport series;
        readonly MaturityCalendar? calendar;
        readonly double h;
        readonly double[] held, supply, send, receive, stock, next, ready, previous;
        readonly double[] keys = new double[4096];
        readonly bool improve;
        readonly Dictionary<int,double> expected = new();
        readonly List<double[]> rows = new();
        readonly Dictionary<int,double[]> byRoad = new();
        readonly int[] label;
        double offered, admitted, external, rejected, completed, escaped, removed, wait, roadTime;
        double maxError, l1, maxKey, allocatorError;
        int firstError = -1;
        public bool Valid => firstError < 0 && allocatorError < 1e-9;

        public Replay(PhysicalRunInput input, int site, int split, bool lift)
        {
            p=input;
            focal=site;
            parts=split;
            improve=lift;
            h=5d/parts;
            var region=new Site(p,site);
            roads=region.Roads.Order().ToArray();
            foreach(int i in roads) byRoad[i]=new double[4]; // time, peak, entries, exits
            exits=region.Exits;
            local=roads.Select((i,j)=>(i,j)).ToDictionary(x=>x.i,x=>x.j);
            var g=p.Demand.Graph;
            exit=exits.Single(i=>g.Links[i].From==g.Links[site].To);
            queues=Enumerable.Range(0,p.Queues.Length).Where(q=>local.ContainsKey(p.Queues[q].Link)).ToArray();
            slots=roads.SelectMany(i=>Enumerable.Range(p.LinkCommodityStart[i],p.LinkCommodityCount[i])).ToArray();
            cells=p.LinkOnly ? [] : roads.SelectMany(i=>Enumerable.Range(p.LinkFirst[i],p.LinkCells[i])).ToArray();
            links=new LinkBoundaries(roads.Select(i=>g.Links[i]).ToArray(),h);
            Assert.Equal(h,p.LinkOnly ? links.Grid.StepSeconds : p.StepSeconds);
            node=new UrbanNodeAllocator(p,new LinkDiagram[p.LinkCount],[]);
            int size=144*roads.Length;
            series=new AggregateReport { Admitted=new double[size], Discharge=new double[size],
                EndStock=new double[size], RoadTime=new double[size] };
            if(p.LinkOnly)
            {
                var delays=new (long,double)[p.LinkCount];
                foreach(int i in roads) delays[i]=links.Forward[local[i]];
                calendar=new MaturityCalendar(p.Commodities,delays,PhysicalRunInput.MemoryCeiling,true,region.Roads);
            }
            held=new double[p.Queues.Length];
            supply=new double[p.LinkCount];
            send=new double[p.CellCount];
            receive=new double[p.CellCount];
            stock=new double[p.SlotCount];
            next=new double[p.SlotCount];
            ready=new double[p.LinkSlots];
            previous=new double[p.LinkCount];
            label=p.Commodities.Select(c=>4*c.Destination+2*c.Purpose+c.Leg).ToArray();
        }

        int Id(PhysicalStepRequest r)=> r.Source ? ~r.QueueIndex : p.LinkCommodityStart[r.FromLink]+r.Slot;
        static int Id(LinkRequest r)=>r.From<0 ? ~r.Index : r.Index;
        void Compare(double error,int tick)
        {
            error=Math.Abs(error);
            maxError=Math.Max(maxError,error);
            l1+=error;
            if(error>1e-9 && firstError<0) firstError=tick;
        }

        void Prepare(int tick)
        {
            if(calendar!=null)
            {
                links.Read(tick);
                calendar.Mature(tick,(k,x)=>ready[k]+=x);
                foreach(int i in roads)
                {
                    int j=local[i];
                    supply[i]=links.Receiving[j];
                    double total=0;
                    for(int k=p.LinkCommodityStart[i]; k<p.LinkCommodityStart[i]+p.LinkCommodityCount[i]; k++)
                        total+=ready[k];
                    double cap=links.Sending[j];
                    Assert.InRange(Math.Abs(total-links.Uncapped[j]),0,1e-8);
                    if(total<=links.Links[j].Capacity*h && total-cap<=LinkTolerance.Link(links.A[j],links.B[j],links.Links[j].Storage))
                        cap=total;
                    double factor=total>cap ? cap/total : 1;
                    for(int k=p.LinkCommodityStart[i]; k<p.LinkCommodityStart[i]+p.LinkCommodityCount[i]; k++)
                        if(ready[k]>0) node.Add(k,i,p.Commodities[k].Next,p.Commodities[k].SignalGroup,ready[k]*factor);
                }
                return;
            }
            foreach(int j in cells)
            {
                var c=p.Cells[j];
                Array.Clear(next,c.SlotBase,c.SlotCount);
                PhysicalRunInput.Sending(c,Sum(c),out send[j],out receive[j]);
                if(j==p.LinkFirst[c.Link]) supply[c.Link]=receive[j];
            }
            foreach(int j in cells)
            {
                var c=p.Cells[j];
                double total=Sum(c);
                if(total<=1e-15) continue;
                int last=c.SlotCount-1;
                while(stock[c.SlotBase+last]==0) last--;
                double flow=c.Stop ? send[j] : Math.Min(send[j],receive[c.NextCell]), moved=0;
                for(int l=0;l<=last;l++)
                {
                    int s=c.SlotBase+l, k=p.LinkCommodityStart[c.Link]+l;
                    double x=stock[s];
                    if(x==0) continue;
                    if(c.Stop)
                    {
                        next[s]+=x;
                        node.Add(k,c.Link,p.Commodities[k].Next,p.Commodities[k].SignalGroup,flow*x/total);
                    }
                    else
                    {
                        double y=Math.Clamp(l==last ? flow-moved : x*flow/total,0,x);
                        moved+=y;
                        next[s]+=x-y;
                        next[p.Cells[c.NextCell].SlotBase+l]+=y;
                    }
                }
            }
        }
        double Sum(CellModel c)
        {
            double total=0;
            for(int s=c.SlotBase;s<c.SlotBase+c.SlotCount;s++) total+=stock[s];
            return total;
        }

        void Apply(LinkRequest r,int tick)
        {
            bool source=r.From<0, inside=local.ContainsKey(r.From), enters=local.ContainsKey(r.To);
            double x=r.Amount;
            var q=source ? p.Queues[r.Index] : default;
            var c=source ? default : p.Commodities[r.Index];
            int key=source ? q.Destination*4+q.Purpose*2+q.Leg : label[r.Index];
            if(source && enters)
            {
                held[r.Index]-=x;
                admitted+=x;
            }
            else if(inside)
            {
                if(calendar!=null)
                {
                    ready[r.Index]-=x;
                    links.Leave[local[r.From]]+=x;
                }
                else next[p.Cells[p.LinkFirst[r.From]+p.LinkCells[r.From]-1].SlotBase+
                    r.Index-p.LinkCommodityStart[r.From]]-=x;
                if(!enters)
                {
                    keys[key]-=x;
                    if(r.To<0) completed+=x; else escaped+=x;
                }
            }
            else if(enters)
            {
                external+=x;
                rejected+=r.Demand-x;
                keys[key]+=x;
            }
            if(!enters || x==0) return;
            if(calendar!=null) links.Enter[local[r.To]]+=x;
            int start=source ? q.TransitionStart : c.TransitionStart;
            int count=source ? q.TransitionCount : c.TransitionCount;
            double remaining=x;
            for(int j=0;j<count;j++)
            {
                var t=p.Transitions[start+j];
                double y=j==count-1 ? remaining : Math.Min(remaining,x*t.Probability);
                remaining-=y;
                if(calendar!=null) calendar.Admit(tick,t.TargetSlot,y);
                else next[t.TargetSlot]+=y;
            }
            Assert.Equal(0d,remaining);
        }

        public void Step(int n,Frame f,int[] allRoads,int[] allExits,int[] allQueues,bool native)
        {
            int bin=n/120;
            double discharge=0,request=0,entry=0,area=0,limit=0,competitor=0,grant=0;
            LinkRequest[]? frozen=null;
            if(native)
            {
                // Reallocate identical city vectors in reverse order, including all access competitors.
                node.Count=0;
                foreach(int i in exits) supply[i]=f.Supply[Array.IndexOf(allExits,i)];
                Prepare(n);
                frozen=node.Requests[..node.Count];
                node.Count=0;
                expected.Clear();
                foreach(var r in f.Requests.Reverse())
                {
                    bool own=local.ContainsKey(r.FromLink);
                    if(!own && !local.ContainsKey(r.ToLink) && !exits.Contains(r.ToLink)) continue;
                    node.Add(r.Source ? r.QueueIndex : Id(r),r.FromLink,r.ToLink,own ? r.Group : 0,
                        own ? r.BeforeSignal : r.BeforeReceiver);
                    expected.Add(Id(r),r.Actual);
                }
                node.Allocate(n,bin,h,supply);
                for(int j=0;j<node.Count;j++)
                {
                    var r=node.Requests[j];
                    allocatorError=Math.Max(allocatorError,Math.Abs(r.Amount-expected[Id(r)]));
                }
            }
            for(int sub=0;sub<parts;sub++)
            {
                int tick=n*parts+sub;
                node.Count=0;
                if(!native) Prepare(tick);
                else
                {
                    frozen!.CopyTo(node.Requests,0);
                    node.Count=frozen.Length;
                }
                foreach(int i in exits) supply[i]=f.Supply[Array.IndexOf(allExits,i)]/parts;
                if(improve) supply[exit]=Math.Min(h,supply[exit]+.2*h);
                limit+=supply[exit];
                foreach(var r in f.Requests)
                    if(!local.ContainsKey(r.FromLink) && (exits.Contains(r.ToLink) ||
                        (!r.Source && local.ContainsKey(r.ToLink))))
                        node.Add(r.Source ? r.QueueIndex : Id(r),r.FromLink,r.ToLink,0,r.BeforeReceiver/parts);
                double before=queues.Sum(q=>held[q]);
                foreach(var (q,rate) in p.QueueRates[bin])
                {
                    var src=p.Queues[q];
                    if(!local.ContainsKey(src.Link)) continue;
                    held[q]+=rate*h;
                    offered+=rate*h;
                    keys[src.Destination*4+src.Purpose*2+src.Leg]+=rate*h;
                }
                foreach(int q in queues)
                    if(held[q]>0) node.Add(q,-1,p.Queues[q].Link,0,held[q]);
                node.Allocate(tick,bin,h,supply);
                for(int j=0;j<node.Count;j++)
                {
                    var r=node.Requests[j];
                    if(native)
                    {
                        expected.Remove(Id(r),out double target);
                        Compare(r.Amount-target,n);
                    }
                    if(r.From==focal) discharge+=r.Amount;
                    if(r.From==focal && r.To==exit) grant+=r.Amount;
                    if(byRoad.TryGetValue(r.From,out var from)) from[3]+=r.Amount;
                    if(byRoad.TryGetValue(r.To,out var to)) to[2]+=r.Amount;
                    if(r.From==focal && r.To==exit) request+=r.Provisional;
                    if(r.To==exit && r.From!=focal) competitor+=r.Provisional;
                    if(r.To==focal) entry+=r.Amount;
                    Apply(r,tick);
                }
                if(native) foreach(double x in expected.Values) Compare(x,n);
                if(calendar!=null) links.Commit(tick,bin,series);
                foreach(int j in cells)
                {
                    var c=p.Cells[j];
                    for(int l=0;l<c.SlotCount;l++)
                    {
                        int s=c.SlotBase+l;
                        double x=next[s];
                        if(x < -1e-10) throw new InvalidOperationException("Negative cell mass");
                        if(x<=RoadFlow.RoundoffCutoff)
                        {
                            removed+=x;
                            keys[label[p.LinkCommodityStart[c.Link]+l]]-=x;
                            x=0;
                        }
                        stock[s]=x;
                    }
                    if(Sum(c)>c.Geometry.Storage+1e-9) throw new InvalidOperationException("Storage");
                }
                foreach(int i in roads)
                {
                    int j=local[i];
                    double mass=calendar!=null ? links.A[j]-links.B[j] : 0;
                    if(calendar==null)
                        for(int a=0;a<p.LinkCells[i];a++) mass+=Sum(p.Cells[p.LinkFirst[i]+a]);
                    double dt=h*(mass+previous[i])/2;
                    roadTime+=dt;
                    byRoad[i][0]+=dt;
                    byRoad[i][1]=Math.Max(byRoad[i][1],mass);
                    if(i==focal) area+=dt;
                    previous[i]=mass;
                    if(native) Compare(mass-f.Stock[Array.IndexOf(allRoads,i)],n);
                }
                foreach(int q in queues)
                {
                    // AggregateRun.Commit applies its cutoff to external queues too.
                    if(calendar==null && held[q]<=RoadFlow.RoundoffCutoff)
                    {
                        var src=p.Queues[q];
                        keys[src.Destination*4+src.Purpose*2+src.Leg]-=held[q];
                        removed+=held[q];
                        held[q]=0;
                    }
                    if(native) Compare(held[q]-f.Held[Array.IndexOf(allQueues,q)],n);
                }
                wait+=h*(before+queues.Sum(q=>held[q]))/2;
                if((tick+1)%(120*parts)==0)
                {
                    var residual=(double[])keys.Clone();
                    foreach(int q in queues)
                    {
                        var src=p.Queues[q];
                        residual[src.Destination*4+src.Purpose*2+src.Leg]-=held[q];
                    }
                    foreach(int k in slots)
                    {
                        int i=p.Commodities[k].Link;
                        if(calendar!=null) residual[label[k]]-=ready[k]+calendar.InspectSlot(tick,k);
                        else for(int a=0;a<p.LinkCells[i];a++)
                            residual[label[k]]-=stock[p.Cells[p.LinkFirst[i]+a].SlotBase+k-p.LinkCommodityStart[i]];
                    }
                    maxKey=Math.Max(maxKey,residual.Max(x=>Math.Abs(x)));
                }
            }
            rows.Add([previous[focal],discharge,entry,queues.Sum(q=>held[q]),area,request,limit,competitor,grant]);
        }
        public object Result()
        {
            double residual=offered+external-completed-escaped-removed-previous.Sum()-held.Sum();
            Assert.InRange(Math.Abs(residual),0,1e-7);
            Assert.InRange(maxKey,0,1e-7);
            return new {focal,exit,h,improve,offered,admitted,external,rejected,completed,escaped,removed,wait,roadTime,
                residual,maxKey,maxError,l1,firstError,allocatorError,road=previous.Sum(),queue=held.Sum(),byRoad,rows};
        }
    }

    [Fact]
    public void FocusedReplay()
    {
        if(Environment.GetEnvironmentVariable("FOCUS7D")!="1") return;
        var basic=Compile(false);
        PhysicalRunInput Input(int count,int split)
        {
            var p=PhysicalRunInput.Compile(basic.Demand,basic.Settings,new PhysicalOptions {
                LinkOnly=count==0,Resolution=new CtmResolution { CellTargetMeters=384d/Math.Max(1,count),
                    MaxStepSeconds=5d/split,MatchLinkTriangle=true }});
            Assert.Null(p.Failure);
            return p;
        }
        var mixed=Input(0,1);
        var valid=new HashSet<int>(Sites);
        void Run(string tape,bool native)
        {
            using var reader=new StreamReader(new GZipStream(File.OpenRead(Path.Combine(Root,tape+".gz")),CompressionMode.Decompress));
            var header=JsonDocument.Parse(reader.ReadLine()!).RootElement;
            Assert.Equal(City,header.GetProperty("City").GetString());
            int[] Indices(string name)=>header.GetProperty(name).Deserialize<int[]>()!;
            int[] roads=Indices("roads"), exits=Indices("exits"), queues=Indices("queues");
            var runs=new Dictionary<string,Replay>();
            foreach(int i in valid)
            {
                bool c=tape=="Matched";
                if(native) runs[$"{i}-{(c?"A":"D")}"]=new(c?basic:mixed,i,1,false);
                else
                {
                    runs[$"{i}-{(c?"B":"C")}"]=new(c?mixed:basic,i,1,false);
                    if(c==(i==1771))
                    {
                        foreach(int count in new[]{4,8,16,0})
                            runs[$"{i}-fine{count}"]=new(Input(count,4),i,4,false);
                        foreach(bool lift in new[]{true,false})
                            foreach(bool m in new[]{true,false})
                                runs[$"{i}-{(m?"M":"C4")}-{(lift?"lift":"restore")}"]=new(m?mixed:basic,i,1,lift);
                    }
                }
            }
            for(int n=0;n<Steps;n++)
            {
                var f=JsonSerializer.Deserialize<Frame>(reader.ReadLine()!)!;
                foreach(var run in runs.Values) run.Step(n,f,roads,exits,queues,native);
            }
            Assert.Null(reader.ReadLine());
            foreach(var (id,run) in runs)
            {
                File.WriteAllText(Path.Combine(Root,id+".json"),JsonSerializer.Serialize(new {City,tape,id,native,result=run.Result()}));
                if(native && !run.Valid) valid.Remove(int.Parse(id.Split('-')[0]));
            }
        }
        Run("Matched",true);
        var first=valid.ToArray();
        valid.UnionWith(Sites);
        Run("L5",true);
        valid.IntersectWith(first);
        if(valid.Count>0) { Run("Matched",false); Run("L5",false); }
        Assert.Equal(2,valid.Count);
    }
}
