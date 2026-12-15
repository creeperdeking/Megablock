using System.Runtime.InteropServices;

namespace Megablock;

// A route's middle is the entire directed sequence from its first explicit
// link through its last. The tail additionally includes the local approach
// which would become internal if another crossing were prepended.
internal readonly record struct AreaPath(ulong Tail,ulong Middle,ulong Ends,int Prefix,int Count,double Length)
{
    internal const ulong Mixed=1;
    internal AreaPath Add(int road,bool retained)
    {
        if (!retained && Middle==0) return new(0,0,0,0,0,Length+1);
        ulong tail=Tail==Mixed ? Mixed : Mix(Tail,(uint)road);
        if (!retained) return new(tail,Middle,Ends,Prefix+1,Count,Length+1);
        ulong ends=((ulong)(uint)road<<32)|(Middle==0 ? (uint)road : (uint)Ends);
        return new(tail,tail,ends,Prefix+1,Prefix+1,Length+1);
    }

    // Only declare a common sequence if *all* positive branches agree.
    // The full expected length still uses the actual policy probabilities.
    internal AreaPath Join(AreaPath path,double share,bool first)
    {
        if (first) return path with { Length=path.Length*share };
        return this with {
            Middle=Middle==path.Middle ? Middle : Mixed,
            Tail=Tail==path.Tail ? Tail : Mixed,
            Length=Length+path.Length*share
        };
    }

    private static ulong Mix(ulong suffix,uint link)
    {
        // SplitMix64 finalizer. Zero and one are reserved for local and tied.
        ulong x=unchecked(suffix+0x9E3779B97F4A7C15UL+link);
        x=unchecked((x^(x>>30))*0xBF58476D1CE4E5B9UL);
        x=unchecked((x^(x>>27))*0x94D049BB133111EBUL);
        return (x^(x>>31))|2UL;
    }
}

internal sealed class PathCounts
{
    private struct Seen { internal int Last; internal double First; }
    private readonly Dictionary<ulong,Seen> _sequences=new();
    private readonly HashSet<ulong> _ends=new();
    private readonly HashSet<long> _markets=new();
    private long _total,_local,_tied,_groups,_unique,_within,_one;
    private double _weight,_sharedWeight,_localWeight,_tiedWeight,_sharedLinks,_middleLinks,_allLinks,_oneWeight;

    internal void Record(AreaPath p,int destination,int originGroup,int destinationGroup,double weight)
    {
        _total++;
        _weight+=weight;
        _allLinks+=p.Length*weight;
        _markets.Add(((long)originGroup<<32)|(uint)destinationGroup);
        if (p.Middle==0) { _local++; _localWeight+=weight; return; }
        if (p.Middle==AreaPath.Mixed) { _tied++; _tiedWeight+=weight; return; }
        if (p.Count==1) { _one++; _oneWeight+=weight; }
        _ends.Add(p.Ends);
        _middleLinks+=weight*p.Count;
        ref var entry=ref CollectionsMarshal.GetValueRefOrAddDefault(_sequences,p.Middle,out bool exists);
        if (!exists || entry.Last!=destination) _within++;
        entry.Last=destination;
        if (!exists) { entry.First=weight; _unique++; return; }
        if (entry.First>0) { _groups++; _unique--; }
        _sharedWeight+=entry.First+weight;
        _sharedLinks+=(entry.First+weight)*p.Count;
        entry.First=0;
    }

    internal double Links=>_allLinks;
    internal double Weight=>_weight;
    internal void Print(string label)
    {
        if (_sequences.Count!=_groups+_unique) throw new InvalidDataException("Sequence accounting mismatch.");
        Console.WriteLine($"GP-182 paths {label} records {_total} weight {_weight:R} markets {_markets.Count} local {_local} localWeight {_localWeight:R} mixed {_tied} mixedWeight {_tiedWeight:R} singleRoad {_one} singleWeight {_oneWeight:R} ports {_ends.Count} within {_within} sequences {_sequences.Count} repeated {_groups} singleton {_unique} sharedWeight {_sharedWeight:R} allLinks {_allLinks:R} middleLinks {_middleLinks:R} sharedLinks {_sharedLinks:R}");
    }
}

internal sealed partial class WorkTree
{
    internal void MiddlePaths(bool[] retained,AreaPath[] scratch,AreaPath[] result,long[] words,int[] first)
    {
        if (_page!=null)
        {
            _page.ReadArray(_first,words,0,_count);
            _page.ReadArray(_origins,first,0,result.Length);
        }
        for (int i=0;i<_count;i++)
        {
            int l=_page==null ? _steps![i].Road : (int)words[i];
            int suffix=_page==null ? _steps![i].Suffix : (int)(words[i]>>32);
            var prior=suffix<0 ? default : scratch[suffix];
            scratch[i]=prior.Add(l,retained[l]);
        }
        for (int i=0;i<result.Length;i++)
        {
            int j=_page==null ? _start![i] : first[i];
            result[i]=j<0 ? default : scratch[j];
        }
    }
}

internal sealed partial class AccessRoutes
{
    internal void MeasurePaths(bool[] retained,int[] groups,double[] amounts,bool shopping,double scale,
        double expectedOut,double expectedBack,CancellationToken token)
    {
        int n=groups.Length;
        var outward=new PathCounts();
        var homeward=new PathCounts();
        var scratch=new AreaPath[Math.Max(_nodes,Links)];
        var origins=new AreaPath[n];
        var words=new long[Links];
        var first=new int[n];
        var read=Policies();
        long same=0;
        double sameWeight=0;
        for (int d=0;d<n;d++)
        {
            token.ThrowIfCancellationRequested();
            if (d%1024==0) Console.WriteLine($"GP-182 destinations {shopping} {d}");
            if (shopping)
            {
                var policy=read(d);
                foreach (int i in policy.Order)
                {
                    AreaPath path=default;
                    int start=policy.Offset[i];
                    for (int p=start;p<policy.Offset[i+1];p++)
                    {
                        int l=policy.Edge[p];
                        var next=scratch[Graph.Links[l].To].Add(l,retained[l]);
                        path=path.Join(next,policy.Share[p],p==start);
                    }
                    scratch[i]=path;
                }
                for (int i=0;i<n;i++)
                {
                    int start=policy.Offset[_nodes+i];
                    AreaPath path=default;
                    for (int p=start;p<policy.Offset[_nodes+i+1];p++)
                        path=path.Join(scratch[policy.Edge[p]],policy.Share[p],p==start);
                    origins[i]=path;
                }
            }
            else if (Direct(d) is {} tree) tree.MiddlePaths(retained,scratch,origins,words,first);
            else Array.Clear(origins);
            for (int h=0;h<n;h++)
            {
                double a=amounts[h*n+d],b=amounts[d*n+h];
                if (d==h)
                {
                    if (a>0) { same++; sameWeight+=a; }
                    continue;
                }
                if (a>0) outward.Record(origins[h],d,groups[h],groups[d],a);
                if (b>0) homeward.Record(origins[h],d,groups[h],groups[d],b);
            }
        }
        var name=shopping?"shopping":"work";
        Console.WriteLine($"GP-182 {name} same site {same} weight {sameWeight:R}");
        outward.Print(name+"-out");
        homeward.Print(name+"-back");
        void Check(double x,double y)
        {
            if (!double.IsFinite(x+y) || Math.Abs(x-y)>1e-8*Math.Max(1,Math.Abs(y)))
                throw new InvalidDataException($"Route accounting mismatch {x:R} vs {y:R}");
        }
        Check(outward.Weight,homeward.Weight);
        Check(outward.Links*scale,expectedOut);
        Check(homeward.Links*scale,expectedBack);
        Console.WriteLine($"GP-182 verified {name} link loads {expectedOut:R} {expectedBack:R}");
    }
}
